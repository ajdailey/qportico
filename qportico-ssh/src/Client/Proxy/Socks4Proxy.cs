using System.Buffers.Binary;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>Asks a SOCKS 4a proxy for a connection (SOCKS 4 and 4A by Ying-Da Lee). It has no password.</summary>
internal static class Socks4Proxy
{
    private const byte _version = 4;
    private const byte _connect = 1;
    private const byte _granted = 90;

    /// <summary>Sends the request and reads the answer.</summary>
    /// <param name="stream">The connection to the proxy.</param>
    /// <param name="host">The host.</param>
    /// <param name="user">The user name on the proxy.</param>
    /// <exception cref="SshException">The host is an address of IPv6, which the protocol does not have.</exception>
    /// <exception cref="ProtocolException">The answer is not one of SOCKS 4.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal static async Task<ProxyReply> ConnectAsync(
        ProxyStream stream,
        ProxyDestination host,
        string? user
    )
    {
        await stream.SendAsync(Write(host, user)).ConfigureAwait(false);
        var reply = await stream.ReadAsync(8).ConfigureAwait(false);
        if (reply[0] != 0)
        {
            throw new ProtocolException("The proxy's answer is not one of SOCKS 4.");
        }
        return reply[1] == _granted
            ? new(ProxyResult.Connected)
            : new(ProxyResult.Refused, reply[1]);
    }

    private static byte[] Write(ProxyDestination host, string? user)
    {
        if (host.IsVersion6)
        {
            throw new SshException(SshFailure.Unreachable, "SOCKS 4a has no addresses of IPv6.");
        }
        var port = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(port, (ushort)host.Port);
        var address = host.Address?.GetAddressBytes();
        // 0.0.0.x means that a name follows.
        byte[] name = [];
        if (address is null or [0, 0, 0, _])
        {
            address = [0, 0, 0, 1];
            name = [.. Encoding.ASCII.GetBytes(host.Name), 0];
        }
        return
        [
            _version,
            _connect,
            .. port,
            .. address,
            .. Encoding.UTF8.GetBytes(user ?? ""),
            0,
            .. name,
        ];
    }
}
