using System.IO.Pipelines;
using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;

namespace QPortico.App.Session;

/// <summary>Follows an attempt. Called from its worker.</summary>
internal interface IAttemptOwner
{
    /// <summary>The size to start the shell with.</summary>
    ScreenSize WantedSize { get; }

    /// <summary>The login succeeded.</summary>
    void LoggedIn(SshAttempt attempt, SshProtection protection);

    /// <summary>The shell has started with a size.</summary>
    void ShellOpened(SshAttempt attempt, ScreenSize size);

    /// <summary>Output has arrived or ended.</summary>
    void OutputReady();
}

/// <summary>
/// One connection: login, shell and transfer until its end. One worker connects and reads, a second
/// one writes, so a host that does not read holds up neither the output nor a key. The owner's
/// worker calls the members.
/// </summary>
internal sealed class SshAttempt : IAsyncDisposable
{
    /// <summary>
    /// The most output held for the emulator. It bounds what still shows after Ctrl+C in a flood.
    /// </summary>
    internal const int OutputBytes = 128 * 1024;

    private const int _readBytes = 16 * 1024;
    private const string _terminalType = "xterm-256color";

    private readonly Pipe _output = new(
        new PipeOptions(pauseWriterThreshold: OutputBytes, resumeWriterThreshold: OutputBytes / 2)
    );
    private readonly CancellationTokenSource _cancel = new();
    private readonly TaskCompletionSource _finished = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly Lock _shellLock = new();
    private readonly SessionServices _services;
    private readonly OsTraits _os;
    private readonly Workers _workers;
    private readonly IAttemptOwner _owner;
    private readonly ILogger _log;
    private readonly UserNameMask _mask;
    private ITerminalChannel? _shell;
    private Task _canceling = Task.CompletedTask;

    internal SshAttempt(
        SessionServices services,
        OsTraits os,
        Workers workers,
        IAttemptOwner owner,
        ILogger log,
        UserNameMask mask
    )
    {
        _services = services;
        _os = os;
        _workers = workers;
        _owner = owner;
        _log = log;
        _mask = mask;
    }

    /// <summary>The output. It completes at the end.</summary>
    internal PipeReader Output => _output.Reader;

    /// <summary>What goes to the host.</summary>
    internal OutgoingData Outgoing { get; } = new();

    /// <summary>How it ended; set before <see cref="Output"/> completes.</summary>
    internal SessionState End { get; private set; } = new SessionCanceled();

    /// <summary>Starts connecting.</summary>
    /// <returns>False once the workers are closed.</returns>
    internal bool Start(Destination destination, SessionQuestions questions) =>
        _workers.TryStart("session-read", stop => RunAsync(destination, questions, stop));

    /// <summary>Tells the host the size, while the shell runs.</summary>
    internal void Resize(ScreenSize size)
    {
        lock (_shellLock)
        {
            _shell?.Resize(size.Cells, size.Cell);
        }
    }

    /// <summary>Ends it early; returns at once.</summary>
    internal void Cancel()
    {
        if (!_cancel.IsCancellationRequested)
        {
            _canceling = _cancel.CancelAsync();
        }
    }

    /// <summary>Waits until the connection is closed, then frees the rest.</summary>
    public async ValueTask DisposeAsync()
    {
        await _finished.Task;
        await _canceling;
        await Output.CompleteAsync();
        _cancel.Dispose();
    }

    private async Task RunAsync(
        Destination destination,
        SessionQuestions questions,
        CancellationToken stop
    )
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, _cancel.Token);
        try
        {
            End = await ServeAsync(destination, questions, linked.Token);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            End = new SessionCanceled();
        }
        catch (PlanException e)
        {
            _log.LogInformation(
                "{Destination}: not connected, {Reason}",
                destination.Address,
                e.Message
            );
            End = new SessionNotStarted(e);
        }
        catch (SshException e)
        {
            _log.LogInformation(
                "{Destination}: {Failure}, {Reason}",
                destination.Address,
                e.Failure,
                e.Message
            );
            End = new SessionFailed(e);
        }
        catch (Exception e)
        {
            _log.LogError(e, "Connecting to {Destination} failed", destination.Address);
            End = new SessionFailed(new SshException(SshFailure.Other, e.Message, e));
        }
        finally
        {
            Outgoing.Close();
            await _output.Writer.CompleteAsync();
            _finished.SetResult();
            _owner.OutputReady();
        }
    }

    private async Task<SessionState> ServeAsync(
        Destination destination,
        SessionQuestions questions,
        CancellationToken cancel
    )
    {
        var plan = await new TargetBuilder(_services, _os, _log, _mask).BuildAsync(
            destination,
            cancel
        );
        questions.ShowPlan(plan);
        if (plan.Doubt is { } doubt && !await questions.AllowRouteAsync(doubt, cancel))
        {
            throw new PlanException(
                PlanProblem.NotAllowed,
                "the user did not agree to connect without some lines of the configuration"
            )
            {
                Doubt = doubt,
            };
        }
        await using var connection = await _services.Ssh.ConnectAsync(
            plan.Target,
            questions,
            cancel
        );
        _owner.LoggedIn(this, connection.Protection);
        await using var tunnels = new SessionTunnels(connection, questions.ShowTunnel, _log);
        tunnels.Open(plan.Tunnels);
        var size = _owner.WantedSize;
        await using var shell = await connection.OpenShellAsync(
            _terminalType,
            size.Cells,
            size.Cell,
            cancel
        );
        lock (_shellLock)
        {
            _shell = shell;
        }
        _owner.ShellOpened(this, size);
        using var writing = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = _workers.TryStart("session-write", _ =>
            WriteAsync(shell, written, writing.Token)
        );
        try
        {
            await ReadAsync(shell, cancel);
            return new SessionEnded(await shell.WaitForExitAsync(cancel));
        }
        catch (IOException e)
        {
            _log.LogInformation(
                "{Destination}: connection lost, {Reason}",
                destination.Address,
                e.Message
            );
            return new SessionLost((e as SshException)?.JumpHost)
            {
                Program = e is SshException { Failure: SshFailure.ProgramEnded } end ? end : null,
            };
        }
        finally
        {
            lock (_shellLock)
            {
                _shell = null;
            }
            Outgoing.Close();
            await writing.CancelAsync();
            if (started)
            {
                await written.Task;
            }
        }
    }

    private async Task ReadAsync(ITerminalChannel shell, CancellationToken cancel)
    {
        while (true)
        {
            var count = await shell.ReadAsync(_output.Writer.GetMemory(_readBytes), cancel);
            if (count == 0)
            {
                return;
            }
            _output.Writer.Advance(count);
            var flush = _output.Writer.FlushAsync(cancel);
            // Before the wait: a full buffer waits for the emulator, which waits for this call.
            _owner.OutputReady();
            await flush;
        }
    }

    private async Task WriteAsync(
        ITerminalChannel shell,
        TaskCompletionSource written,
        CancellationToken cancel
    )
    {
        try
        {
            await Outgoing.DrainAsync(shell.WriteAsync, cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // The shell has ended.
        }
        catch (IOException)
        {
            // The far end no longer reads; the reader reports the end.
            Outgoing.Close();
        }
        finally
        {
            written.SetResult();
        }
    }
}
