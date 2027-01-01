using System.Net;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// An open login. It runs the receive flow, the send flow and the keep-alive as three background tasks, and
/// owns the <see cref="OpenLogin"/>.
/// </summary>
/// <remarks>
/// <see cref="Announce"/> records the first reason for the end and ends every wait of a caller.
/// <see cref="Shut"/> closes the stream, which ends the flows. The last flow to end disposes the login: a
/// cipher that is cleared under a packet would encrypt the rest of it with a key of zeros. Then it closes the
/// connection to the jump host.
/// </remarks>
#pragma warning disable CA1001 // The sources have no timer and no handle, and an end can come late.
internal sealed class Connection : ISshConnection
#pragma warning restore CA1001
{
    /// <summary>The time for <c>DISCONNECT</c> to go out. A host that reads nothing uses it up.</summary>
    internal static readonly TimeSpan GoodbyeLimit = TimeSpan.FromSeconds(1);

    private readonly OpenLogin _login;
    private readonly SshTarget _target;
    private readonly IClientLog _log;
    private readonly TimeProvider _time;
    private readonly SendLoop _sender;
    private readonly ChannelTable _channels;
    private readonly GlobalRequests _requests;
    private readonly HostListeners _listeners;
    private readonly ConnectionTunnels _tunnels;
    private readonly ForwardedAgent? _agent;
    private readonly CancellationTokenSource _closed = new();

    /// <summary>
    /// Stops the keep-alive and the tunnels. Not <see cref="Closed"/>, where a caller can have work that takes long.
    /// </summary>
    private readonly CancellationTokenSource _stop = new();

    private readonly TaskCompletionSource _finished = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private SshException? _reason;
    private int _running;
    private int _disposed;

    private Connection(
        OpenLogin login,
        SshTarget target,
        IClientLog log,
        Workers workers,
        TimeProvider time,
        Func<DnsEndPoint, CancellationToken, Task<Link>> connect,
        AgentAccess? agent
    )
    {
        (_login, _target, _log, _time) = (login, target, log, time);
        _sender = new SendLoop(login.Link);
        _channels = new ChannelTable(_sender);
        _requests = new GlobalRequests(_sender);
        _listeners = new HostListeners(_requests, log, time);
        var tunnels = new TunnelSet(target.Tunnels, log, workers, time, _stop.Token)
        {
            Connect = connect,
        };
        _tunnels = new ConnectionTunnels(_channels, _listeners, tunnels, time);
        _agent = target.AgentForwarding is { } forwarding
            ? new ForwardedAgent(
                forwarding,
                agent ?? throw new ArgumentNullException(nameof(agent)),
                login.Exchange ?? throw new ArgumentException("No key exchange.", nameof(login)),
                workers,
                log,
                time
            )
            : null;
        Closed = _closed.Token;
    }

    public SshProtection Protection => _login.Protection;

    public CancellationToken Closed { get; }

    /// <summary>Takes over a login and starts to receive.</summary>
    /// <param name="login">Belongs to the connection from now on.</param>
    /// <param name="target">What to run and how often to look for the host.</param>
    /// <param name="log">Learns why the connection ended.</param>
    /// <param name="workers">Run its tasks. When they close, the connection ends.</param>
    /// <param name="time">The clock.</param>
    /// <param name="connect">Reaches the target of a remote tunnel; a test gives its own.</param>
    /// <param name="agent">What agent forwarding needs; required when the target turns it on.</param>
    internal static Connection Start(
        OpenLogin login,
        SshTarget target,
        IClientLog log,
        Workers workers,
        TimeProvider time,
        Func<DnsEndPoint, CancellationToken, Task<Link>>? connect = null,
        AgentAccess? agent = null
    )
    {
        var connection = new Connection(
            login,
            target,
            log,
            workers,
            time,
            connect ?? SocketLink.ConnectAsync,
            agent
        );
        var receiver = new ReceiveLoop(
            login.Link,
            connection._channels,
            connection._requests,
            new ChannelOpeners(
                connection._sender,
                connection._channels,
                connection._listeners,
                connection._agent
            ),
            connection._sender
        );
        var keepAlive = new KeepAlive(login.Link, connection._requests, target.KeepAlive, time);
        (string, Func<Task>)[] flows =
        [
            ("ssh-receive", receiver.RunAsync),
            ("ssh-send", connection._sender.RunAsync),
            ("ssh-keep-alive", () => keepAlive.RunAsync(connection._stop.Token)),
        ];
        connection._running = flows.Length;
        foreach (var (name, flow) in flows)
        {
            if (!workers.TryStart(name, stop => connection.RunAsync(flow, stop)))
            {
                connection.End(ProgramCloses());
                // Its end is awaited in DisposeAsync.
                _ = connection.FlowEndedAsync();
            }
        }
        return connection;
    }

    public Task<ITerminalChannel> OpenShellAsync(
        string terminalType,
        TerminalSize size,
        CancellationToken cancel
    ) => OpenShellAsync(terminalType, size, default, cancel);

    public async Task<ITerminalChannel> OpenShellAsync(
        string terminalType,
        TerminalSize size,
        CellPixels cell,
        CancellationToken cancel
    )
    {
        var program = SessionChannel.Program(
            _target.Variables,
            _target.StartCommand,
            terminalType,
            size,
            cell
        );
        return new Shell(
            await StartAsync(SessionChannel.ShellWindow, program, cancel).ConfigureAwait(false)
        );
    }

    public async Task<ISshCommand> StartCommandAsync(string command, CancellationToken cancel)
    {
        var program = SessionChannel.Program(_target.Variables, command);
        return new Command(
            await StartAsync(SessionChannel.CommandWindow, program, cancel).ConfigureAwait(false)
        );
    }

    public Task<ISshTunnel> OpenLocalTunnelAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    ) => _tunnels.OpenLocalAsync(listen, target, cancel);

    public Task<ISshTunnel> OpenProxyTunnelAsync(DnsEndPoint listen, CancellationToken cancel) =>
        _tunnels.OpenProxyAsync(listen, cancel);

    public async Task<ISshTunnel> OpenRemoteTunnelAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    )
    {
        cancel.ThrowIfCancellationRequested();
        return await _tunnels.OpenRemoteAsync(listen, target, cancel).ConfigureAwait(false);
    }

    /// <inheritdoc cref="ConnectionTunnels.OpenWayAsync"/>
    internal Task<Channel> OpenWayAsync(string host, int port, CancellationToken cancel) =>
        _tunnels.OpenWayAsync(host, port, cancel);

    /// <summary>
    /// Ends every channel, says goodbye and closes the connection. Returns once its tasks have ended, also
    /// for a second caller.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            if (Announce(new SshException(SshFailure.ConnectionLost, "It was closed here.")))
            {
                _sender.SayGoodbye();
                await _sender
                    .Ended.WaitAsync(GoodbyeLimit, _time)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            // Before any other wait: the send flow can be in a write that only this ends.
            Shut();
        }
        await _tunnels.DisposeAsync().ConfigureAwait(false);
        if (_agent is not null)
        {
            await _agent.DisposeAsync().ConfigureAwait(false);
        }
        await _finished.Task.ConfigureAwait(false);
    }

    private async Task<SessionChannel> StartAsync(
        int window,
        List<OwnRequest> program,
        CancellationToken cancel
    )
    {
        try
        {
            return await SessionChannel
                .StartAsync(_channels, window, program, _time, _agent, cancel)
                .ConfigureAwait(false);
        }
        catch (ProtocolException e)
        {
            throw Break(e);
        }
    }

    /// <summary>A caller has found that the host breaks a rule: ends the connection.</summary>
    /// <returns>The reason, for this caller.</returns>
    private SshException Break(ProtocolException e)
    {
        var reason = Explain(e);
        End(reason);
        return reason.Copy();
    }

    /// <summary>Runs one flow. Its failure ends the connection, and so does the end of the program.</summary>
    private async Task RunAsync(Func<Task> flow, CancellationToken stop)
    {
        try
        {
            await using var closing = stop.Register(() => End(ProgramCloses()))
                .ConfigureAwait(false);
            await flow().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // The keep-alive was told to stop. DISCONNECT can still be on its way, so the link stays open.
        }
        catch (Exception e)
        {
            End(Explain(e));
            if (e is not (IOException or ProtocolException or ObjectDisposedException))
            {
                // An error of ours: the workers log it with its trace.
                throw;
            }
        }
        finally
        {
            await FlowEndedAsync().ConfigureAwait(false);
        }
    }

    private async Task FlowEndedAsync()
    {
        if (Interlocked.Decrement(ref _running) == 0)
        {
            try
            {
                _login.Dispose();
            }
            finally
            {
                await EndWayAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task EndWayAsync()
    {
        try
        {
            if (_login.Way is { } way)
            {
                await way.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _finished.TrySetResult();
        }
    }

    /// <summary>Ends the connection at once. Only the first reason counts.</summary>
    private void End(SshException reason)
    {
        Announce(reason);
        Shut();
    }

    /// <summary>Records why the connection ends, and ends every wait of a caller.</summary>
    /// <returns>Whether it is the first reason.</returns>
    private bool Announce(SshException reason)
    {
        if (Interlocked.CompareExchange(ref _reason, reason, null) is not null)
        {
            return false;
        }
        _log.Information(
            $"The connection to {_target.Host} port {_target.Port} has ended: "
                + ShownText.Of(reason.Message)
        );
        _stop.Cancel();
        _channels.End(reason);
        _requests.End(reason);
        _ = CancelClosedAsync();
        return true;
    }

    /// <summary>Closes the stream. Both flows end, whatever they wait for.</summary>
    private void Shut()
    {
        _login.Link.Close();
        _sender.Stop();
    }

    /// <summary>The callers' own code runs on other threads, so it cannot hold up the end.</summary>
    private async Task CancelClosedAsync()
    {
        try
        {
            await _closed.CancelAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _log.Warning(
                $"A callback failed at the end of a connection: {ShownText.Of(e.Message)}"
            );
        }
    }

    private static SshException Explain(Exception failure) =>
        failure as SshException
        ?? new SshException(
            failure is IOException or ObjectDisposedException
                ? SshFailure.ConnectionLost
                : SshFailure.Other,
            failure.Message,
            failure
        );

    private static SshException ProgramCloses() =>
        new(SshFailure.ConnectionLost, "The program closes.");
}
