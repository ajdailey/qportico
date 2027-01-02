using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Logging;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>What is new in a session.</summary>
/// <param name="Frame">What the terminal shows now, or null when that did not change.</param>
/// <param name="Title">The title the program set, or null when that did not change.</param>
/// <param name="Bell">True when the program rang the bell.</param>
internal readonly record struct SessionUpdate(TerminalFrame? Frame, string? Title, bool Bell);

/// <summary>
/// A terminal and its connection. One worker is the only caller of the emulator and owns the
/// session's state; the calls reach it as messages, from any thread. Messages go before output, and
/// output is interpreted in small pieces, so a key is quick during a flood. At most one frame waits
/// for the UI thread, and the next is captured once it was taken, so the display's pace limits the
/// captures and the last state always arrives.
/// </summary>
internal sealed class TerminalSession : IAttemptOwner
{
    /// <summary>The rows kept above the screen.</summary>
    internal const int Scrollback = 10_000;

    /// <summary>The most output interpreted between two looks at the messages: about 1 ms.</summary>
    private const int _pieceBytes = 8 * 1024;

    private const int _wheelRows = 3;

    private readonly AppServices _services;
    private readonly ISessionListener _listener;
    private readonly UserNameMask _mask;
    private readonly ILogger _log;
    private readonly UpdateHold _hold;
    private readonly HiddenOutputWatch _hidden;
    private readonly EmulatorReports _reports;
    private readonly SessionFrames _frames;
    private readonly SessionSize _size;

    private readonly ConcurrentQueue<Action<ITerminalEmulator>> _messages = [];
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite }
    );

    // Shared with the callers.
    private int _announced;

    // The session's worker only.
    private CancellationToken _stop;
    private HostRequest _request;
    private SessionState _state = new SessionConnecting();
    private SshAttempt? _attempt;
    private bool _closing;

    /// <summary>Set at the end of the worker: nothing takes messages after it.</summary>
    private volatile bool _stopped;

    /// <summary>Creates a session; <see cref="Start"/> connects it.</summary>
    /// <param name="services">The shared services.</param>
    /// <param name="request">Where to connect.</param>
    /// <param name="listener">Follows the session.</param>
    /// <param name="pictures">Draws the pictures of its frames.</param>
    /// <param name="settle">Waits out <see cref="SessionSize.SettleTime"/>.</param>
    /// <param name="clock">Measures how long an update holds the frames back.</param>
    internal TerminalSession(
        AppServices services,
        HostRequest request,
        ISessionListener listener,
        IPictureCache pictures,
        Func<CancellationToken, Task>? settle = null,
        TimeProvider? clock = null
    )
    {
        _services = services;
        _request = request;
        _listener = listener;
        _mask = new UserNameMask(services.Names);
        _mask.AddUser(request.Typed.User ?? "");
        _log = new MaskedLog(services.Logs.CreateLogger<TerminalSession>(), _mask);
        clock ??= TimeProvider.System;
        _hold = new UpdateHold(services.Workers, clock, Wake);
        _hidden = new HiddenOutputWatch(services.Workers, clock, Wake, hidden =>
            services.Ui.Post("session-hidden-output", () => listener.OutputHidden(hidden))
        );
        _frames = new SessionFrames(pictures, _log);
        _reports = new EmulatorReports(() => _attempt?.Outgoing, Announce);
        _size = new SessionSize(
            services.Workers,
            settle ?? (stop => Task.Delay(SessionSize.SettleTime, stop)),
            Send,
            size => _attempt?.Resize(size)
        )
        {
            ShowsPictures = services.Settings.Current.Pictures,
        };
    }

    /// <summary>The setting at the start; <see cref="SetPictures"/> changes it later.</summary>
    internal bool ShowsPictures
    {
        init => _size.ShowsPictures = value;
    }

    /// <summary>Starts an attempt; a test can let a login run before the start returns.</summary>
    internal Func<SshAttempt, SessionQuestions, bool>? Starting { private get; init; }

    /// <summary>The size the view last asked for, as the host gets it.</summary>
    public ScreenSize WantedSize => _size.Wanted;

    /// <summary>The number of messages the worker has not taken.</summary>
    internal int Waiting => _messages.Count;

    /// <summary>Starts the worker and the first attempt.</summary>
    /// <param name="colors">The starting colors.</param>
    /// <returns>False once the workers are closed.</returns>
    internal bool Start(TerminalColors colors) =>
        _services.Workers.TryStart("session", stop => RunAsync(colors, stop));

    /// <summary>Connects again; does nothing unless the session has ended.</summary>
    internal void ConnectAgain() => Send(ConnectAgain);

    /// <summary>Uses a saved host from the next attempt on, in place of what was typed.</summary>
    internal void SaveAs(SavedTarget saved) => Send(_ => _request = HostRequest.Of(saved));

    /// <summary>Ends the attempt or the connection.</summary>
    internal void Cancel() => Send(_ => _attempt?.Cancel());

    /// <summary>Ends the connection and the worker, which then disposes everything.</summary>
    internal void Close() => Send(_ => _closing = true);

    internal void Press(TerminalKeyPress key) =>
        Send(emulator =>
        {
            if (_state.IsLive)
            {
                emulator.Press(key);
            }
            else if (key is { Key: TerminalKey.Enter, Action: TerminalKeyAction.Press })
            {
                ConnectAgain(emulator);
            }
        });

    internal void Type(string text) => SendLive(emulator => emulator.Type(text));

    internal void Paste(string text) => SendLive(emulator => emulator.Paste(text));

    internal void Focus(bool focused) => SendLive(emulator => emulator.Focus(focused));

    /// <summary>Sends a mouse event other than a wheel step.</summary>
    internal void Mouse(TerminalMouse mouse) => SendLive(emulator => emulator.Send(mouse));

    /// <summary>Sends a wheel step to the program, or scrolls when it does not take it.</summary>
    /// <param name="mouse">The step.</param>
    /// <param name="scroll">True to scroll in any case.</param>
    internal void Wheel(TerminalMouse mouse, bool scroll) =>
        Send(emulator =>
        {
            if (scroll || !_state.IsLive || !emulator.Send(mouse))
            {
                Scroll(emulator, mouse.Action == MouseAction.WheelUp ? _wheelRows : -_wheelRows);
            }
        });

    internal void ScrollTo(int offset) => Send(emulator => emulator.ScrollTo(offset));

    internal void StartSelection(int column, int row, SelectionUnit unit) =>
        Send(emulator => emulator.StartSelection(column, row, unit));

    /// <summary>Moves the end of the selection, after scrolling for a drag past the edge.</summary>
    internal void ExtendSelection(int column, int row, int scrollRows) =>
        Send(emulator =>
        {
            if (scrollRows != 0)
            {
                Scroll(emulator, scrollRows);
            }
            emulator.ExtendSelection(column, row);
        });

    internal void SelectAll() => Send(emulator => emulator.SelectAll());

    internal void ClearSelection() => Send(emulator => emulator.ClearSelection());

    /// <summary>Hands the selected text to <see cref="ISessionListener.Copied"/>.</summary>
    /// <param name="kind">Where the text goes.</param>
    internal void Copy(ClipboardKind kind) =>
        Send(emulator =>
        {
            var text = emulator.SelectedText(_stop);
            if (text.Length > 0)
            {
                _services.Ui.Post("session-copied", () => _listener.Copied(text, kind));
            }
        });

    internal void SetColors(TerminalColors colors) => Send(emulator => emulator.SetColors(colors));

    /// <summary>Shows pictures or not. Without them the host does not learn the size of a cell.</summary>
    internal void SetPictures(bool shown) =>
        Send(emulator =>
        {
            _size.ShowsPictures = shown;
            emulator.SetPictures(shown);
            _attempt?.Resize(_size.Current);
        });

    /// <summary>
    /// Tells whether the terminal shows. While it does not, the session holds no picture beside those of the
    /// emulator.
    /// </summary>
    internal void SetShown(bool shown)
    {
        if (!shown)
        {
            // Here too, because the worker may have ended.
            _frames.DropPictures();
        }
        Send(_ => _frames.SetShown(shown));
    }

    /// <summary>Ends the control string that hides the output; what it hid is lost.</summary>
    internal void ShowOutput() => Send(emulator => emulator.ShowOutput());

    /// <summary>
    /// Ends what a program turned on or changed, also one that crashed. The text stays, and the host gets
    /// nothing.
    /// </summary>
    internal void Reset() => SendLive(emulator => emulator.Reset(keepsText: true));

    /// <summary>Changes the size; <see cref="SessionSize"/> decides when it applies.</summary>
    /// <param name="size">The size in cells.</param>
    /// <param name="cell">The size of a cell; <see cref="CellPixels.Limited"/> is applied.</param>
    internal void Resize(TerminalSize size, CellPixels cell)
    {
        if (_size.Ask(new ScreenSize(size, cell.Limited())))
        {
            Send(emulator => _size.Change(emulator, _state is SessionConnected));
        }
    }

    /// <summary>Returns what is new. Call on the UI thread.</summary>
    /// <param name="shown">False to leave the frame, for a terminal that is not visible.</param>
    internal SessionUpdate Take(bool shown)
    {
        // First, so that what arrives from here on is announced again.
        Interlocked.Exchange(ref _announced, 0);
        var frame = shown ? _frames.Take() : null;
        if (frame is not null)
        {
            Wake();
        }
        return new SessionUpdate(frame, _reports.TakeTitle(), _reports.TakeBell());
    }

    void IAttemptOwner.LoggedIn(SshAttempt attempt, SshProtection protection) =>
        Send(_ =>
        {
            if (attempt == _attempt)
            {
                Change(new SessionConnected(protection));
            }
        });

    void IAttemptOwner.ShellOpened(SshAttempt attempt, ScreenSize size) =>
        Send(_ =>
        {
            if (attempt == _attempt && _size.Current != size)
            {
                // The size changed while the shell was starting.
                attempt.Resize(_size.Current);
            }
        });

    void IAttemptOwner.OutputReady() => Wake();

    private void Send(Action<ITerminalEmulator> message)
    {
        _messages.Enqueue(message);
        if (_stopped)
        {
            // After the entry, so one that races with the end of the worker goes too.
            _messages.Clear();
        }
        Wake();
    }

    private void SendLive(Action<ITerminalEmulator> message) =>
        Send(emulator =>
        {
            if (_state.IsLive)
            {
                message(emulator);
            }
        });

    private void Wake() => _wake.Writer.TryWrite(true);

    private void Announce()
    {
        if (Interlocked.Exchange(ref _announced, 1) == 0)
        {
            _services.Ui.Post("session-update", _listener.UpdateReady);
        }
    }

    private async Task RunAsync(TerminalColors colors, CancellationToken stop)
    {
        _stop = stop;
        try
        {
            var size = _size.Begin();
            using var emulator = _services.Sessions.Terminals.Create(
                size.Cells,
                Scrollback,
                colors,
                _reports
            );
            emulator.SetCellPixels(size.Cell);
            emulator.SetPictures(_size.ShowsPictures);
            Connect();
            await InterpretAsync(emulator, stop);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Without the message, which can quote output or a key.
            _log.LogError(
                FailureText.Quiet(e),
                "The terminal of {Destination} failed",
                _request.Typed.Address
            );
            Change(new SessionBroken());
        }
        finally
        {
            _stopped = true;
            _messages.Clear();
            _frames.Forget();
            if (_closing)
            {
                _frames.Take();
            }
            if (_attempt is not null)
            {
                _attempt.Cancel();
                await _attempt.DisposeAsync();
            }
        }
    }

    private async Task InterpretAsync(ITerminalEmulator emulator, CancellationToken stop)
    {
        while (true)
        {
            while (!_closing && _messages.TryDequeue(out var message))
            {
                message(emulator);
                _frames.Touch();
            }
            if (_closing)
            {
                return;
            }
            stop.ThrowIfCancellationRequested();
            var more = await InterpretPieceAsync(emulator);
            _hold.Observe(emulator);
            _hidden.Observe(emulator);
            if (_frames.IsWanted && _hold.Allows(emulator))
            {
                _frames.Publish(emulator);
                Announce();
            }
            if (!more && _messages.IsEmpty)
            {
                await _wake.Reader.ReadAsync(stop);
            }
        }
    }

    /// <summary>Interprets some output.</summary>
    /// <returns>False when none waits.</returns>
    private async ValueTask<bool> InterpretPieceAsync(ITerminalEmulator emulator)
    {
        if (_attempt is not { } attempt || !attempt.Output.TryRead(out var read))
        {
            return false;
        }
        var piece = read.Buffer.Slice(0, Math.Min(read.Buffer.Length, _pieceBytes));
        var written = 0L;
        foreach (var part in piece)
        {
            var count = emulator.Write(part.Span);
            written += count;
            if (count < part.Length)
            {
                // The rest waits in the reader until the messages had their turn.
                break;
            }
        }
        var ended = read.IsCompleted && written == read.Buffer.Length;
        attempt.Output.AdvanceTo(read.Buffer.GetPosition(written));
        _hidden.Wrote(written);
        _frames.Touch();
        if (ended)
        {
            _attempt = null;
            await attempt.DisposeAsync();
            if (emulator.Updating)
            {
                emulator.EndUpdate();
            }
            TerminalResets.Write(emulator, TerminalResets.AtEnd);
            Change(attempt.End);
        }
        return true;
    }

    private void ConnectAgain(ITerminalEmulator emulator)
    {
        if (_attempt is null)
        {
            TerminalResets.Write(emulator, TerminalResets.BeforeConnecting);
            Connect();
        }
    }

    private void Connect()
    {
#pragma warning disable CA2000 // One that does not start holds nothing to free.
        var attempt = new SshAttempt(
            _services.Sessions with
            {
                Tunnels = _services.Settings.Current.Tunnel.ToLimits(),
            },
            _services.Os,
            _services.Workers,
            this,
            _log,
            _mask
        );
#pragma warning restore CA2000
        // Both before the start: a quick login already reports its banner and notices during it, and the state
        // takes away those of the login before.
        _services.Ui.Post("session-banner", () => _listener.BannerChanged([]));
        _request = _request.Refresh(_services.Sessions.SavedHosts);
        Change(new SessionConnecting(_request));
        var questions = new SessionQuestions(_services.Ui, _listener);
        if (Starting?.Invoke(attempt, questions) ?? attempt.Start(_request, questions))
        {
            _attempt = attempt;
        }
        else
        {
            Change(attempt.End);
        }
    }

    private void Change(SessionState state)
    {
        _state = state;
        _services.Ui.Post("session-state", () => _listener.StateChanged(state));
    }

    private void Scroll(ITerminalEmulator emulator, int rows) =>
        emulator.ScrollTo(Math.Max(0, _frames.Latest(emulator).ScrollOffset + rows));
}
