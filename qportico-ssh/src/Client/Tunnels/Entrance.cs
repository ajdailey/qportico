using System.Net;
using System.Net.Sockets;
using QPortico.Core.Util.Os;

namespace QPortico.Ssh.Client.Tunnels;

/// <summary>Where a tunnel accepts connections. Disposing it frees the address.</summary>
internal interface IEntrance : IDisposable
{
    IReadOnlyList<EndPoint> Listening { get; }

    /// <exception cref="SocketException">The address failed; the next connection can succeed.</exception>
    /// <exception cref="ObjectDisposedException">No more connections come.</exception>
    Task<Link> AcceptAsync(CancellationToken cancel);
}

/// <summary>An address on this computer.</summary>
internal sealed class LocalEntrance : IEntrance
{
    private readonly Socket _socket;
    private volatile bool _isClosed;

    /// <exception cref="SocketException">The address cannot be used.</exception>
    internal LocalEntrance(IPEndPoint listen)
    {
        _socket = new Socket(listen.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            OsTraits.Current.KeepAddress(_socket);
            _socket.Bind(listen);
            _socket.Listen();
            Listening = [_socket.LocalEndPoint!];
        }
        catch
        {
            _socket.Dispose();
            throw;
        }
    }

    public IReadOnlyList<EndPoint> Listening { get; }

    /// <summary>Fails when another program listens at an address, and leaves the address free.</summary>
    /// <param name="address">One address, with the port of a socket that listens at all of them.</param>
    /// <exception cref="SocketException">The address is in use, or the system does not say.</exception>
    internal static void Probe(IPEndPoint address)
    {
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        // Without it, the socket at all addresses is in the way.
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.Bind(address);
    }

    /// <summary>
    /// Accepts the next client that is still there. One that has gone is no failure of the address: the tunnel
    /// pauses after a failure, and a program could make it do so.
    /// </summary>
    public async Task<Link> AcceptAsync(CancellationToken cancel)
    {
        while (true)
        {
            Socket socket;
            try
            {
#pragma warning disable CA2000 // Open closes the socket or gives it to the link, which the caller owns.
                socket = await AcceptOwnAsync(cancel).ConfigureAwait(false);
            }
            catch (SocketException e)
                when (e.SocketErrorCode
                        is SocketError.ConnectionAborted
                            or SocketError.ConnectionReset
                )
            {
                // This client has gone, and nobody waits for it.
                continue;
            }
            if (Open(socket) is { } link)
            {
                return link;
            }
#pragma warning restore CA2000
        }
    }

    /// <summary>
    /// Accepts into a socket of our own. When the address closes, Windows can have given the socket a client and still
    /// report a failure. Nobody else closes it then, and the client waits without an end.
    /// </summary>
    private async Task<Socket> AcceptOwnAsync(CancellationToken cancel)
    {
        var own = new Socket(_socket.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await _socket.AcceptAsync(own, cancel).ConfigureAwait(false);
            return own;
        }
        catch (SocketException e) when (_isClosed)
        {
            own.Dispose();
            throw new ObjectDisposedException("The address is closed.", e);
        }
        catch
        {
            own.Dispose();
            throw;
        }
    }

    /// <summary>Makes a link for a client.</summary>
    /// <returns>Null when the client has gone. Its socket is closed then.</returns>
    internal static Link? Open(Socket socket)
    {
        try
        {
            socket.NoDelay = true;
            return new SocketLink(socket)
            {
                Origin = ShownOrigin((IPEndPoint)socket.RemoteEndPoint!),
            };
        }
        catch (Exception e) when (e is SocketException or IOException)
        {
            // Some systems refuse to set or tell anything about it; the stream refuses it with an IOException.
            socket.Dispose();
            return null;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The address as the host is told it: IPv4 in its own form, and no zone, which names a network card of this
    /// computer.
    /// </summary>
    internal static IPEndPoint ShownOrigin(IPEndPoint client)
    {
        var address = client.Address;
        return new IPEndPoint(
            address.IsIPv4MappedToIPv6
                ? address.MapToIPv4()
                : new IPAddress(address.GetAddressBytes()),
            client.Port
        );
    }

    /// <summary>
    /// Ends the listening before it closes the socket. On Linux a program that is just starting has a copy of every
    /// handle for some milliseconds, and the port would stay in use as long.
    /// </summary>
    public void Dispose()
    {
        if (_isClosed)
        {
            return;
        }
        _isClosed = true;
        try
        {
            _socket.Shutdown(SocketShutdown.Both);
        }
        catch (SocketException)
        {
            // Windows and macOS have this only for connections, and there the close is enough.
        }
        _socket.Dispose();
    }
}
