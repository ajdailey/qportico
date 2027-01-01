using System.Net;
using System.Net.Sockets;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

public sealed class SocketLinkTests
{
    /// <summary>
    /// The program would take a part of the data for the whole. It waits in a read: with unread data on our side the
    /// system sends a reset in any case, which hides the difference.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_program_sees_an_abort_as_a_reset(bool halfCloses)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        for (var i = 0; i < 50; i++)
        {
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, CancellationToken.None);
            var stream = client.GetStream();
            using var link = new SocketLink(
                await listener.AcceptSocketAsync(CancellationToken.None)
            );
            if (halfCloses)
            {
                client.Client.Shutdown(SocketShutdown.Send);
                Assert.Equal(0, await link.Stream.ReadAsync(new byte[1], CancellationToken.None));
            }
            await link.Stream.WriteAsync(new byte[] { 1 }, CancellationToken.None);
            await stream.ReadExactlyAsync(new byte[1], CancellationToken.None);
            var reset = TunnelClient.ResetAsync(
                stream.ReadAsync(new byte[1], CancellationToken.None).AsTask()
            );

            link.Abort();

            await reset;
        }
    }
}
