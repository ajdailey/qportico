using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Many connections in one tunnel to a real server.</summary>
public sealed class TunnelPlaceTests() : OpenSshHostTests(Subject.Own)
{
    /// <summary>The server cannot tell the tunnel that the target ignores the end.</summary>
    [Theory]
    [InlineData("local")]
    [InlineData("proxy")]
    public async Task A_closed_client_gives_way_although_its_target_stays_open(string kind)
    {
        const int places = 3;
        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var address = new DnsEndPoint("127.0.0.1", ((IPEndPoint)target.LocalEndpoint).Port);
        await using var host = await StartAsync();
        var time = new ManualTime();
        await using var connection = await ConnectAsync(host, places, time);
        await using var tunnel = await TunnelClient.OpenAsync(connection, kind, address);
        var kept = new List<TcpClient>();
        try
        {
            for (var i = 0; i < 2 * places; i++)
            {
                if (i >= places)
                {
                    await TunnelClient.FallSilentAsync(tunnel, time, places);
                }
                using (await TunnelClient.DialAsync(tunnel, kind, address))
                {
                    kept.Add(
                        await target.AcceptTcpClientAsync(CancellationToken.None).AsTask().Bounded()
                    );
                }
                // The end has passed the tunnel.
                await TunnelClient.EndedAsync(kept[^1]);
            }
            Assert.Equal(places, ((Tunnel)tunnel).Open);
        }
        finally
        {
            kept.ForEach(each => each.Dispose());
        }
    }

    /// <summary>The server takes no more data either, and the write to it waits.</summary>
    [Theory]
    [InlineData("local")]
    [InlineData("proxy")]
    public async Task A_client_gives_way_when_its_target_does_not_read(string kind)
    {
        using var target = new TcpListener(IPAddress.Loopback, 0);
        target.Start();
        var address = new DnsEndPoint("127.0.0.1", ((IPEndPoint)target.LocalEndpoint).Port);
        await using var host = await StartAsync();
        var time = new ManualTime();
        await using var connection = await ConnectAsync(host, 1, time);
        await using var tunnel = await TunnelClient.OpenAsync(connection, kind, address);
        using var client = await TunnelClient.DialAsync(tunnel, kind, address);
        using var kept = await AcceptAsync();
        var writing = WriteAsync();

        var next = AcceptAsync();
        // The clock moves only after a refusal: past an hour of it, the client would ask for new keys.
        while (!next.IsCompleted)
        {
            using var other = await TunnelClient.TryAskAsync(tunnel, kind, address);
            await Task.WhenAny(
                    next,
                    other is null ? Task.CompletedTask : TunnelClient.ClosedAsync(other)
                )
                .Bounded();
            time.Advance(Tunnel.LeastSilence);
        }

        (await next).Dispose();
        await Assert.ThrowsAsync<IOException>(() => writing.Bounded());

        Task<TcpClient> AcceptAsync() =>
            target.AcceptTcpClientAsync(CancellationToken.None).AsTask().Bounded();

        async Task WriteAsync()
        {
            while (true)
            {
                await client.GetStream().WriteAsync(new byte[32_768], CancellationToken.None);
            }
        }
    }

    /// <summary>Each byte arrives in its own connection, with new keys meanwhile.</summary>
    [Theory]
    [InlineData("local")]
    [InlineData("proxy")]
    [InlineData("remote")]
    public async Task Data_of_connections_side_by_side_stays_whole(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = await StartAsync("RekeyLimit 1M");
        await using var connection = await ConnectAsync(Target(host));
        await using var tunnel = await TunnelClient.OpenAsync(connection, kind, echo.Address);

        await Task.WhenAll(Enumerable.Range(1, 12).Select(TalkAsync)).Bounded();

        async Task TalkAsync(int number)
        {
            var data = RandomNumberGenerator.GetBytes(number * 60_000);
            using var client = await TunnelClient.DialAsync(tunnel, kind, echo.Address);
            var stream = client.GetStream();
            using var received = new MemoryStream();

            await Extensions.Together(
                $"Transfer {number}",
                ("writer", WriteAsync()),
                ("reader", stream.CopyToAsync(received, CancellationToken.None))
            );
            Assert.Equal([.. data, .. "goodbye"u8], received.ToArray());

            async Task WriteAsync()
            {
                await stream.WriteAsync(data, CancellationToken.None);
                client.Client.Shutdown(SocketShutdown.Send);
            }
        }
    }

    /// <summary>Connects with a clock that the test moves. The keep-alive would run by it.</summary>
    private Task<ISshConnection> ConnectAsync(OpenSshHost host, int places, ManualTime time)
    {
        ((SshConnector)Connector).Time = time;
        return ConnectAsync(
            Target(host) with
            {
                Tunnels = new SshTunnelLimits { Connections = places },
                KeepAlive = TimeSpan.Zero,
            }
        );
    }
}
