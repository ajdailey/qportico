using System.Net;
using System.Net.Sockets;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// A port of this computer that refuses every connection: a socket has it and does not listen. A port given back is free
/// for the next socket without a port of its own, such as the host of the same test.
/// </summary>
internal sealed class RefusingPort : IDisposable
{
    private readonly Socket _socket = new(
        AddressFamily.InterNetwork,
        SocketType.Stream,
        ProtocolType.Tcp
    );

    internal RefusingPort() => _socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));

    internal int Number => ((IPEndPoint)_socket.LocalEndPoint!).Port;

    public void Dispose() => _socket.Dispose();
}
