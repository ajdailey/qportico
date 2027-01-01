using System.Net;
using System.Net.Sockets;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// A port of this computer that refuses every connection, as no socket has it. It is one of <see cref="UnusedPort"/>:
/// a port that the system gave and got back goes to the next socket, such as the host of the same test. Do not hold it
/// with a socket that does not listen, which macOS can leave without an answer.
/// </summary>
internal static class RefusingPort
{
    internal static Task<int> FindAsync() =>
        UnusedPort.OpenAsync(port =>
        {
            using var socket = new Socket(
                AddressFamily.InterNetwork,
                SocketType.Stream,
                ProtocolType.Tcp
            );
            socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return Task.FromResult(port);
        });
}
