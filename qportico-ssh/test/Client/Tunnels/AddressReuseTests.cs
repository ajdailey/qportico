using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>
/// Tunnels that open again at an address. Runs alone: a program that another test starts has the open sockets of
/// this process for a moment, and a closed one keeps its address until then.
/// </summary>
[CollectionDefinition(nameof(AddressReuseTests), DisableParallelization = true)]
[Collection(nameof(AddressReuseTests))]
public sealed class AddressReuseTests
{
    /// <summary>The tunnel's own connections must not keep its address after it was closed.</summary>
    [Fact]
    public async Task Its_address_is_free_again_after_a_connection()
    {
        using var first = await UnusedPort.OpenAsync(port =>
            Task.FromResult(new LocalEntrance(new IPEndPoint(IPAddress.Loopback, port)))
        );
        var address = (IPEndPoint)first.Listening[0];
        first.Dispose();
        for (var i = 0; i < 3; i++)
        {
            using var entrance = Again(address);
            using var client = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await client.ConnectAsync(address, CancellationToken.None).AsTask().Bounded();
            using var link = await entrance.AcceptAsync(CancellationToken.None).Bounded();
            link.EndWriting();
            var end = new byte[1];
            Assert.Equal(
                0,
                await client.ReceiveAsync(end, CancellationToken.None).AsTask().Bounded()
            );
            client.Shutdown(SocketShutdown.Send);
            // Both ends have arrived, so only TIME_WAIT is left. In an earlier state a connection can keep the address.
            Assert.Equal(
                0,
                await link.Stream.ReadAsync(end, CancellationToken.None).AsTask().Bounded()
            );
        }
    }

    /// <summary>Names what holds the address when it is not free.</summary>
    private static LocalEntrance Again(IPEndPoint address)
    {
        try
        {
            return new LocalEntrance(address);
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            var system = IPGlobalProperties.GetIPGlobalProperties();
            var holders = system
                .GetActiveTcpConnections()
                .Where(each =>
                    each.LocalEndPoint.Port == address.Port
                    || each.RemoteEndPoint.Port == address.Port
                )
                .Select(each => $"{each.LocalEndPoint} to {each.RemoteEndPoint} {each.State}")
                .Concat(
                    system
                        .GetActiveTcpListeners()
                        .Where(each => each.Port == address.Port)
                        .Select(each => $"{each} listens")
                );
            throw new InvalidOperationException(
                $"{address} is in use: {string.Join("; ", holders)}",
                e
            );
        }
    }
}
