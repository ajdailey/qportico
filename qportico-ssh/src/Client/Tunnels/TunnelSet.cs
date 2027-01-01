using System.Net;
using QPortico.Core.Concurrency;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>Lets the host connect to a name or address, and tells it which program here asked for that.</summary>
internal delegate Task<Link> HostDial(
    string host,
    int port,
    IPEndPoint origin,
    CancellationToken cancel
);

/// <summary>
/// The tunnels of a connection. What reaches the host is given to it, so it knows no SSH. Callable from any thread.
/// </summary>
/// <param name="limits">What each tunnel allows.</param>
/// <param name="log">Learns of failed connections.</param>
/// <param name="workers">Run the tunnels.</param>
/// <param name="time">The clock.</param>
/// <param name="closed">The connection has ended: stops the tunnels.</param>
internal sealed class TunnelSet(
    SshTunnelLimits limits,
    IClientLog log,
    Workers workers,
    TimeProvider time,
    CancellationToken closed
)
{
    /// <summary>The time to reach the target of a remote tunnel, whose client waits on the host.</summary>
    internal static readonly TimeSpan ReachLimit = TimeSpan.FromSeconds(30);

    /// <summary>The most connections of one tunnel.</summary>
    internal int MostConnections => limits.Connections;

    private readonly Lock _lock = new();
    private readonly List<Tunnel> _tunnels = [];

    /// <summary>Connects from this computer.</summary>
    internal Func<DnsEndPoint, CancellationToken, Task<Link>> Connect { get; init; } =
        SocketLink.ConnectAsync;

    /// <summary>Opens the addresses on this computer.</summary>
    internal LocalEntrances Entrances { get; init; } = new(log, time);

    /// <summary>Forwards connections made to this computer.</summary>
    /// <param name="listen">See <see cref="ISshConnection.OpenLocalTunnelAsync"/>.</param>
    /// <param name="target">Where the host connects to.</param>
    /// <param name="dial">Lets the host connect.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">An address cannot be used, or the connection has ended.</exception>
    internal Task<ISshTunnel> OpenLocalAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        HostDial dial,
        CancellationToken cancel
    ) =>
        ListenAsync(
            listen,
            async place =>
            {
                try
                {
                    return await WatchedDial
                        .RunAsync(place, endLeaves: false, left =>
                            dial(target.Host, target.Port, place.Near.Origin!, left)
                        )
                        .ConfigureAwait(false);
                }
                catch
                {
                    // An end in order would look like an empty answer. A SOCKS client gets a refusal instead.
                    place.Near.Abort();
                    throw;
                }
            },
            cancel
        );

    /// <summary>Serves a SOCKS proxy on this computer. The parameters are those of <see cref="OpenLocalAsync"/>.</summary>
    /// <exception cref="SshException">An address cannot be used, or the connection has ended.</exception>
    internal Task<ISshTunnel> OpenProxyAsync(
        DnsEndPoint listen,
        HostDial dial,
        CancellationToken cancel
    ) =>
        ListenAsync(
            listen,
            place =>
                Socks.ServeAsync(
                    place.Near.Stream,
                    (host, port, _) =>
                        WatchedDial.RunAsync(place, endLeaves: true, left =>
                            dial(host, port, place.Near.Origin!, left)
                        ),
                    limits.Request,
                    time,
                    place.Ended
                ),
            cancel
        );

    /// <summary>Forwards connections made to the host.</summary>
    /// <param name="entrance">The address on the host; the tunnel disposes it.</param>
    /// <param name="target">Where this computer connects to.</param>
    /// <exception cref="SshException">The program is closing.</exception>
    internal ISshTunnel OpenRemote(IEntrance entrance, DnsEndPoint target) =>
        Start(entrance, async place =>
        {
            var far = await ReachAsync(target, place.Ended).ConfigureAwait(false);
            place.Near.Accept();
            return far;
        });

    /// <summary>Stops the tunnels, and returns once they have stopped.</summary>
    internal async Task DisposeAsync()
    {
        Tunnel[] tunnels;
        lock (_lock)
        {
            tunnels = [.. _tunnels];
        }
        foreach (var tunnel in tunnels)
        {
            await tunnel.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<ISshTunnel> ListenAsync(
        DnsEndPoint listen,
        Func<Place, Task<Link?>> connect,
        CancellationToken cancel
    )
    {
        cancel.ThrowIfCancellationRequested();
        if (closed.IsCancellationRequested)
        {
            throw Ended();
        }
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancel, closed);
        try
        {
#pragma warning disable CA2000 // The tunnel disposes it, also when it does not start.
            return Start(
                await Entrances.OpenAsync(listen, either.Token).ConfigureAwait(false),
                connect
            );
#pragma warning restore CA2000
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw Ended();
        }

        static SshException Ended() => new(SshFailure.ConnectionLost, "The connection has ended.");
    }

    private Tunnel Start(IEntrance entrance, Func<Place, Task<Link?>> connect)
    {
        var tunnel = Tunnel.Start(
            entrance,
            connect,
            limits.Connections,
            log,
            workers,
            time,
            closed
        );
        lock (_lock)
        {
            _tunnels.RemoveAll(old => old.Stopped.IsCancellationRequested);
            _tunnels.Add(tunnel);
        }
        return tunnel;
    }

    private async Task<Link> ReachAsync(DnsEndPoint target, CancellationToken cancel)
    {
        using var late = new CancellationTokenSource(ReachLimit, time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(late.Token, cancel);
        try
        {
            return await Connect(target, both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException($"No answer from the target for {ReachLimit.TotalSeconds} s.");
        }
    }
}
