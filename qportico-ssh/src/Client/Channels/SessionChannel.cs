using System.Text;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Client.Wire;
using HostExit = QPortico.Ssh.Client.Wire.ProgramExit;
using ProgramExit = QPortico.Core.Terminal.ProgramExit;

namespace QPortico.Ssh.Client.Channels;

/// <summary>The channel of a program on the host (RFC 4254 Sec 6): how it starts, and how it ended.</summary>
internal sealed class SessionChannel
{
    /// <summary>
    /// The output the host may send ahead of the screen. All of it still shows after Ctrl+C, and a slow
    /// link carries at most this much per round trip.
    /// </summary>
    internal const int ShellWindow = 256 * 1024;

    /// <summary>The same for a command, whose reader is no screen.</summary>
    internal const int CommandWindow = 2 * 1024 * 1024;

    /// <summary>The longest name of a terminal.</summary>
    internal const int LongestTerminal = 256;

    private const int _otherSignal = 255;

    /// <summary>The signals of RFC 4254 Sec 6.10 with their numbers in POSIX.</summary>
    private static readonly Dictionary<string, int> _signals = new(StringComparer.Ordinal)
    {
        ["HUP"] = 1,
        ["INT"] = 2,
        ["QUIT"] = 3,
        ["ILL"] = 4,
        ["ABRT"] = 6,
        ["FPE"] = 8,
        ["KILL"] = 9,
        ["USR1"] = 10,
        ["SEGV"] = 11,
        ["USR2"] = 12,
        ["PIPE"] = 13,
        ["ALRM"] = 14,
        ["TERM"] = 15,
    };

    private readonly Channel _channel;
    private readonly ChannelStream _stream;

    /// <summary>While it lives, the host may use the agent.</summary>
    private IDisposable? _agent;

    /// <summary>Written by the receive flow before the end of the channel shows.</summary>
    private volatile ProgramExit? _exit;

    private SessionChannel(ChannelTable channels, int window)
    {
        _channel = channels.Open(window, TakeRequest);
        _stream = new ChannelStream(_channel);
    }

    /// <summary>Opens a channel and starts a program in it.</summary>
    /// <param name="channels">The channels of the connection.</param>
    /// <param name="window">The output the host can send ahead of the reader.</param>
    /// <param name="requests">Starts the program; each answer is waited for, in order.</param>
    /// <param name="time">The clock.</param>
    /// <param name="agent">What the program may use of the user's agent; null for nothing.</param>
    /// <param name="cancel">Gives the channel up, whenever the host opens it.</param>
    /// <exception cref="SshException">The host refused, gave no answer, or the connection has ended.</exception>
    internal static async Task<SessionChannel> StartAsync(
        ChannelTable channels,
        int window,
        IReadOnlyList<OwnRequest> requests,
        TimeProvider time,
        ForwardedAgent? agent,
        CancellationToken cancel
    )
    {
        cancel.ThrowIfCancellationRequested();
        var session = new SessionChannel(channels, window);
        try
        {
            await session._channel.OpenedAsync(time, cancel).ConfigureAwait(false);
            if (agent is not null)
            {
                session._agent = await agent
                    .JoinAsync(session._channel, time, cancel)
                    .ConfigureAwait(false);
            }
            session._channel.Request(requests);
            foreach (var answer in requests.Select(request => request.Answer).OfType<HostAnswer>())
            {
                await answer.WaitAsync(time, cancel).ConfigureAwait(false);
            }
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>The requests that start a program: the terminal, the variables, then the program.</summary>
    /// <param name="variables">Set where the host allows it. It is not asked whether it did.</param>
    /// <param name="command">The command line; null for the user's shell.</param>
    /// <param name="terminal">The type of the terminal; null for none.</param>
    /// <param name="size">Its size in cells.</param>
    /// <param name="cell">The size of a cell.</param>
    /// <exception cref="SshException">The command or the type is too long for a message.</exception>
    internal static List<OwnRequest> Program(
        IReadOnlyList<SshVariable> variables,
        string? command,
        string? terminal = null,
        TerminalSize size = default,
        CellPixels cell = default
    )
    {
        var requests = new List<OwnRequest>();
        if (terminal is not null)
        {
            ThrowIfTooLong(terminal, LongestTerminal);
            requests.Add(
                new OwnRequest(
                    "pty-req",
                    OwnRequest.Encode((terminal, size, cell), static (ref writer, screen) =>
                        SessionRequests.WriteTerminal(
                            ref writer,
                            screen.terminal,
                            screen.size,
                            screen.cell
                        )
                    ),
                    new HostAnswer()
                )
            );
        }
        requests.AddRange(
            variables.Select(variable => new OwnRequest(
                "env",
                OwnRequest.Encode(variable, static (ref writer, variable) =>
                    SessionRequests.WriteVariable(ref writer, variable.Name, variable.Value)
                )
            ))
        );
        if (command is null)
        {
            requests.Add(new OwnRequest("shell", default, new HostAnswer()));
        }
        else
        {
            // Every implementation takes a packet of 35,000 bytes (RFC 4253 Sec 6.1).
            ThrowIfTooLong(command, SshTarget.LongestCommand);
            requests.Add(
                new OwnRequest(
                    "exec",
                    OwnRequest.Encode(command, static (ref writer, line) =>
                        SessionRequests.WriteCommand(ref writer, line)
                    ),
                    new HostAnswer()
                )
            );
        }
        return requests;
    }

    internal ValueTask<(int Count, bool IsError)> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancel
    ) => _stream.ReadAsync(buffer, cancel);

    internal ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancel) =>
        _stream.WriteAsync(data, cancel);

    internal void CloseInput() => _channel.CloseInput();

    /// <summary>Tells the host the size of the screen. A size not sent yet is replaced.</summary>
    internal void Resize(TerminalSize size, CellPixels cell) =>
        _channel.RequestLatest(
            new OwnRequest(
                "window-change",
                OwnRequest.Encode((size, cell), static (ref writer, screen) =>
                    SessionRequests.WriteSize(ref writer, screen.size, screen.cell)
                )
            )
        );

    /// <summary>Waits until the host has closed the channel.</summary>
    /// <returns>How the program stopped; null when the host does not say.</returns>
    /// <exception cref="IOException">The channel was disposed, or the connection ended, before that.</exception>
    internal async Task<ProgramExit?> WaitForExitAsync(CancellationToken cancel)
    {
        return await _channel.Ended.WaitAsync(cancel).ConfigureAwait(false)
            ? _exit
            : throw _channel.EndOfInput()!;
    }

    internal void Dispose()
    {
        _agent?.Dispose();
        _channel.Dispose();
    }

    /// <summary>The first report of the end counts.</summary>
    private void TakeRequest(string type, ReadOnlySpan<byte> data)
    {
        switch (type)
        {
            case HostExit.StatusType:
                _exit ??= Convert(HostExit.ParseStatus(data));
                break;
            case HostExit.SignalType:
                _exit ??= Convert(HostExit.ParseSignal(data));
                break;
        }
    }

    /// <summary>A status over 2^31 becomes negative, as Windows shows it.</summary>
    private static ProgramExit Convert(HostExit exit) =>
        exit.Signal is { } signal
            ? new ProgramExit(
                _signals.TryGetValue(signal, out var number) ? 128 + number : _otherSignal,
                signal
            )
            : new ProgramExit(unchecked((int)exit.Status.GetValueOrDefault()));

    private static void ThrowIfTooLong(string text, int most)
    {
        if (Encoding.UTF8.GetByteCount(text) > most)
        {
            throw new SshException(
                SshFailure.RequestRefused,
                $"The command or terminal type has more than {most} bytes."
            );
        }
    }
}
