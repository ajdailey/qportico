using System.Net;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>Lets the host connect to an address (RFC 4254 Sec 7.2), for one tunnel or one host behind it.</summary>
/// <param name="channels">The channels of the connection.</param>
/// <param name="time">The clock.</param>
/// <param name="tunnel">Marks the channels of the tunnel.</param>
internal sealed class HostDialer(ChannelTable channels, TimeProvider time, TunnelChannels tunnel)
{
    /// <summary>Connects.</summary>
    /// <param name="host">The name or address, as the host resolves it.</param>
    /// <param name="port">The port there.</param>
    /// <param name="origin">The program that connected to the tunnel. The host is told.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="SshException">The host could not, or the connection has ended.</exception>
    /// <exception cref="TunnelBlockedException">The host still holds too many channels we have given up.</exception>
    internal async Task<Link> DialAsync(
        string host,
        int port,
        IPEndPoint origin,
        CancellationToken cancel
    ) => new ChannelLink(await OpenAsync(host, port, origin, cancel).ConfigureAwait(false));

    /// <inheritdoc cref="DialAsync"/>
    /// <returns>The open channel. The caller disposes it.</returns>
    internal async Task<Channel> OpenAsync(
        string host,
        int port,
        IPEndPoint origin,
        CancellationToken cancel
    )
    {
        if (host.Length == 0 || Encoding.UTF8.GetByteCount(host) > WireLimits.Text)
        {
            throw new SshException(
                SshFailure.RequestRefused,
                "The name of the target is empty or too long."
            );
        }
        var target = new ForwardedConnection(host, port, $"{origin.Address}", origin.Port);
        var type = new OwnRequest(
            "direct-tcpip",
            OwnRequest.Encode(target, static (ref writer, target) => target.Write(ref writer))
        );
        var channel = channels.Open(ChannelLink.Window, null, type, tunnel);
        try
        {
            await channel.OpenedAsync(time, cancel).ConfigureAwait(false);
            return channel;
        }
        catch
        {
            channel.Dispose();
            throw;
        }
    }
}
