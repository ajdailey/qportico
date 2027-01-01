using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// Lets the host use the user's agent through <see cref="AgentFilter"/>: only while the user has it turned on and a
/// program runs whose start asked for it. Callable from any thread.
/// </summary>
internal sealed class ForwardedAgent : IAsyncDisposable
{
    /// <summary>OpenSSH's channel for one program that uses the agent.</summary>
    internal const string ChannelType = "auth-agent@openssh.com";

    /// <summary>The programs that use the agent at once.</summary>
    internal const int MostChannels = 16;

    /// <summary>What a host can send ahead. A longer request comes in parts.</summary>
    internal const int Window = 64 * 1024;

    /// <summary>
    /// The requests at once. A loop on the host then reaches the agent only slowly. Hosts behind it leave half.
    /// </summary>
    internal const int MostRequests = 100;

    /// <summary>The time one request takes to come back.</summary>
    internal static readonly TimeSpan RequestPause = TimeSpan.FromMilliseconds(500);

    private readonly AgentPermission _permission;
    private readonly AgentFilter _filter;
    private readonly Workers _workers;
    private readonly BoundedLog _log;
    private readonly Lock _lock = new();
    private readonly TaskCompletionSource _idle = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private int _programs;
    private int _open;
    private bool _agreed;
    private bool _disposed;

    /// <summary>Starts nothing yet.</summary>
    /// <param name="setting">Which keys the host may see.</param>
    /// <param name="access">Asks the user and finds the agents.</param>
    /// <param name="exchange">What an agent learns about the connection.</param>
    /// <param name="workers">Serve the programs.</param>
    /// <param name="log">Learns what the host does with the agent.</param>
    /// <param name="time">The clock.</param>
    internal ForwardedAgent(
        SshAgentForwarding setting,
        AgentAccess access,
        ExchangeResult exchange,
        Workers workers,
        IClientLog log,
        TimeProvider time
    )
    {
        _workers = workers;
        _log = new BoundedLog(log, time);
        _permission = new AgentPermission(access.Questions, time, log);
        _filter = new AgentFilter(
            new ForwardedKeys(
                setting,
                access.FindAgents ?? (() => AgentEndpoint.Find(access.Os, _log)),
                exchange,
                access.Os,
                time,
                _log
            ),
            _permission,
            new HostAllowance(MostRequests, RequestPause, time),
            () => IsWanted
        );
    }

    /// <summary>Whether a program runs whose start asked for the agent.</summary>
    internal bool IsWanted
    {
        get
        {
            lock (_lock)
            {
                return _programs > 0 && !_disposed;
            }
        }
    }

    /// <summary>Whether <see cref="MostChannels"/> are open.</summary>
    internal bool IsFull
    {
        get
        {
            lock (_lock)
            {
                return _open >= MostChannels;
            }
        }
    }

    /// <summary>Asks the host to give a program the agent, before the program starts.</summary>
    /// <param name="channel">The program's channel.</param>
    /// <param name="time">The clock.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>
    /// Dispose it when the program ends. Null when the host does not take the agent, which ends nothing else.
    /// </returns>
    /// <exception cref="IOException">The host gave no answer, or the channel has ended.</exception>
    internal async Task<IDisposable?> JoinAsync(
        Channel channel,
        TimeProvider time,
        CancellationToken cancel
    )
    {
        // Before the request is out: the host can open a channel before we see that it is.
        var program = new RunningProgram(this);
        var answer = new HostAnswer();
        try
        {
            channel.Request([new OwnRequest("auth-agent-req@openssh.com", default, answer)]);
            await answer.WaitAsync(time, cancel).ConfigureAwait(false);
            lock (_lock)
            {
                _agreed = true;
            }
            return program;
        }
        catch (SshException e) when (e.Failure == SshFailure.RequestRefused)
        {
            lock (_lock)
            {
                // OpenSSH's server agrees once for a connection and refuses the request of each later program,
                // which can use the agent all the same.
                if (_agreed)
                {
                    return program;
                }
            }
            program.Dispose();
            _log.Information("The host does not take the agent");
            return null;
        }
        catch
        {
            program.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens the channel and serves the program behind it. Called by the receive flow, which it does not hold up
    /// and which alone makes the count higher.
    /// </summary>
    internal void Serve(Channel channel)
    {
        lock (_lock)
        {
            _open++;
        }
        if (!_workers.TryStart("ssh-agent", _ => ServeAsync(channel)))
        {
            channel.Dispose();
            Leave();
        }
    }

    private async Task ServeAsync(Channel channel)
    {
        try
        {
            using var link = new ChannelLink(channel);
            using var end = new CancellationTokenSource();
            link.Accept();
            var serving = _filter.ServeAsync(link.Stream, end.Token);
            // A question must not stay when the program behind it, or the connection, is gone. The end of the
            // connection does not run this itself: an agent that is slow to close would hold it up.
            await Task.WhenAny(serving, channel.Ended).ConfigureAwait(false);
            await end.CancelAsync().ConfigureAwait(false);
            await serving.ConfigureAwait(false);
        }
        catch (ProtocolException e)
        {
            _log.Warning(
                $"A program on the host is cut off from the agent: {ShownText.Of(e.Message)}"
            );
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // The program or the connection has ended.
        }
        finally
        {
            Leave();
        }
    }

    private void Leave()
    {
        lock (_lock)
        {
            _open--;
            if (_disposed && _open == 0)
            {
                _idle.TrySetResult();
            }
        }
    }

    /// <summary>Returns once nothing uses an agent. Every channel has ended by then.</summary>
    public async ValueTask DisposeAsync()
    {
        lock (_lock)
        {
            _disposed = true;
            if (_open == 0)
            {
                _idle.TrySetResult();
            }
        }
        await _idle.Task.ConfigureAwait(false);
        _permission.Dispose();
    }

    /// <summary>A program that may use the agent.</summary>
    private sealed class RunningProgram : IDisposable
    {
        private readonly ForwardedAgent _agent;
        private bool _ended;

        internal RunningProgram(ForwardedAgent agent)
        {
            _agent = agent;
            lock (agent._lock)
            {
                agent._programs++;
            }
        }

        public void Dispose()
        {
            lock (_agent._lock)
            {
                _agent._programs -= _ended ? 0 : 1;
                _ended = true;
            }
        }
    }
}

/// <summary>What agent forwarding needs from the program.</summary>
/// <param name="Questions">Asks the user about each signature.</param>
internal sealed record AgentAccess(ISshQuestions Questions)
{
    /// <summary>Opens files.</summary>
    internal OsTraits Os { get; init; } = OsTraits.Current;

    /// <summary>Finds agents in place of the user's.</summary>
    internal Func<IReadOnlyList<IAgentEndpoint>>? FindAgents { get; init; }
}
