using System.Net;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Client.Channels;

/// <summary>Joins the tunnels of a connection to its channels. Callable from any thread.</summary>
/// <param name="channels">The channels of the connection.</param>
/// <param name="listeners">Let the host listen.</param>
/// <param name="tunnels">Runs the tunnels.</param>
/// <param name="time">The clock.</param>
internal sealed class ConnectionTunnels(
    ChannelTable channels,
    HostListeners listeners,
    TunnelSet tunnels,
    TimeProvider time
)
{
    /// <summary>No program has connected here, and the host need not learn more than that.</summary>
    private static readonly IPEndPoint _noOrigin = new(IPAddress.Loopback, 0);

    private readonly TunnelChannels _way = new(connections: 1);

    /// <summary>See <see cref="ISshConnection.OpenLocalTunnelAsync"/>.</summary>
    internal Task<ISshTunnel> OpenLocalAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    ) => tunnels.OpenLocalAsync(listen, target, Dial(), cancel);

    /// <summary>See <see cref="ISshConnection.OpenProxyTunnelAsync"/>.</summary>
    internal Task<ISshTunnel> OpenProxyAsync(DnsEndPoint listen, CancellationToken cancel) =>
        tunnels.OpenProxyAsync(listen, Dial(), cancel);

    /// <summary>See <see cref="ISshConnection.OpenRemoteTunnelAsync"/>.</summary>
    internal async Task<ISshTunnel> OpenRemoteAsync(
        DnsEndPoint listen,
        DnsEndPoint target,
        CancellationToken cancel
    )
    {
#pragma warning disable CA2000 // The tunnel disposes it, also when it does not start.
        return tunnels.OpenRemote(
            await listeners
                .ListenAsync(
                    EveryAddress.Asked(listen.Host),
                    listen.Port,
                    new TunnelChannels(tunnels.MostConnections),
                    cancel
                )
                .ConfigureAwait(false),
            target
        );
#pragma warning restore CA2000
    }

    /// <summary>Has the host connect to another one, as the way to it.</summary>
    /// <inheritdoc cref="HostDialer.OpenAsync"/>
    internal Task<Channel> OpenWayAsync(string host, int port, CancellationToken cancel) =>
        new HostDialer(channels, time, _way).OpenAsync(host, port, _noOrigin, cancel);

    /// <summary>Returns once the tunnels have stopped.</summary>
    internal Task DisposeAsync() => tunnels.DisposeAsync();

    /// <summary>Makes the dialer of one tunnel.</summary>
    private HostDial Dial() =>
        new HostDialer(channels, time, new TunnelChannels(tunnels.MostConnections)).DialAsync;
}
