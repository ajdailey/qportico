using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;
using static QPortico.Ssh.Tests.Fixture.TunnelClient;

namespace QPortico.Ssh.Tests.Contract;

public abstract class TunnelContract(Subject subject) : SshContract(subject)
{
    public static TheoryData<string> Kinds => ["local", "remote", "proxy", "proxy4", "proxy4a"];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Each_direction_ends_on_its_own(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var tunnel = await OpenAsync(connection, kind, echo.Address);

        await Task.WhenAll(
            Enumerable
                .Range(0, 4)
                .Select(async _ =>
                {
                    using var client = await DialAsync(tunnel, kind, echo.Address);
                    Assert.Equal("text" + EchoServer.Goodbye, await TalkAsync(client));
                })
        );
    }

    /// <summary>Both directions at once, more than all buffers on the way hold, and the end behind it.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Much_data_arrives_whole_in_both_directions(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var tunnel = await OpenAsync(connection, kind, echo.Address);
        using var client = await DialAsync(tunnel, kind, echo.Address);
        var stream = client.GetStream();
        var data = RandomNumberGenerator.GetBytes(8_000_000);
        using var received = new MemoryStream();

        await Extensions.Together(
            "Transfer",
            ("writer", WriteAsync()),
            ("reader", stream.CopyToAsync(received, CancellationToken.None))
        );

        Assert.Equal(data.Length + EchoServer.Goodbye.Length, received.Length);
        Assert.True(data.AsSpan().SequenceEqual(received.GetBuffer().AsSpan(0, data.Length)));

        async Task WriteAsync()
        {
            await stream.WriteAsync(data, CancellationToken.None);
            client.Client.Shutdown(SocketShutdown.Send);
        }
    }

    /// <summary>Its data fills every buffer on the way.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_client_that_does_not_read_holds_up_no_other(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var tunnel = await OpenAsync(connection, kind, echo.Address);
        using var stuck = await DialAsync(tunnel, kind, echo.Address);
        var writing = FillAsync(stuck.GetStream());

        using var client = await DialAsync(tunnel, kind, echo.Address);
        Assert.Equal("text" + EchoServer.Goodbye, await TunnelClient.TalkAsync(client));

        Assert.False(writing.IsCompleted);
        stuck.Client.Close();
        var end = await Record.ExceptionAsync(() => writing.Bounded());
        Assert.True(end is IOException or ObjectDisposedException, $"{end}");

        // In pieces: Windows takes a single write of any size at once while its buffer has room.
        static async Task FillAsync(NetworkStream stream)
        {
            var piece = new byte[64 * 1024];
            for (var i = 0; i < 1_000; i++)
            {
                await stream.WriteAsync(piece, CancellationToken.None);
            }
        }
    }

    /// <summary>The target must not wait for a client that has gone.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_reset_ends_the_connection_to_the_target(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var tunnel = await OpenAsync(connection, kind, echo.Address);
        using var client = await DialAsync(tunnel, kind, echo.Address);
        await client.GetStream().WriteAsync(new byte[1], CancellationToken.None);
        await client.GetStream().ReadExactlyAsync(new byte[1], CancellationToken.None);

        client.Client.LingerState = new LingerOption(true, 0);
        client.Client.Close();

        // The server counts a connection a moment after it has begun to answer.
        await Wait.Until(() => echo.Connections.Count == 1);
        await Assert.Single(echo.Connections).Bounded();
        Assert.False(tunnel.Stopped.IsCancellationRequested);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task Disposing_closes_the_open_connections(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        var tunnel = await OpenAsync(connection, kind, echo.Address);
        using var client = await DialAsync(tunnel, kind, echo.Address);
        var stream = client.GetStream();
        await stream.WriteAsync("x"u8.ToArray(), CancellationToken.None);
        Assert.Equal(1, await stream.ReadAsync(new byte[1], CancellationToken.None));

        await tunnel.DisposeAsync().AsTask().Bounded();
        await tunnel.DisposeAsync();

        Assert.True(tunnel.Stopped.IsCancellationRequested);
        await EndedAsync(client);
        await Task.WhenAll(echo.Connections).Bounded();
        Assert.Equal("text", await connection.RunAsync("print text"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_target_that_refuses_leaves_the_tunnel_open(string kind)
    {
        await using var echo = new EchoServer();
        using var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var address = new DnsEndPoint("127.0.0.1", ((IPEndPoint)closed.LocalEndpoint).Port);
        closed.Stop();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var tunnel = await OpenAsync(connection, kind, address);

        for (var i = 0; i < 2; i++)
        {
            await RefusedAsync(tunnel, kind, address);
        }

        Assert.False(tunnel.Stopped.IsCancellationRequested);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_tunnel_takes_as_many_connections_as_the_target_allows(string kind)
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(
            host,
            new SshTunnelLimits { Connections = 2 }
        );
        await using var tunnel = await OpenAsync(connection, kind, echo.Address);
        using var first = await DialAsync(tunnel, kind, echo.Address);
        using var second = await DialAsync(tunnel, kind, echo.Address);

        // A full tunnel of any kind closes the client before it has asked for something.
        await RefusedAsync(tunnel, "local", echo.Address);

        Assert.Equal("text" + EchoServer.Goodbye, await TalkAsync(first));
        Assert.Equal("text" + EchoServer.Goodbye, await TalkAsync(second));
    }

    [Fact]
    public async Task A_silent_proxy_client_is_dropped_after_the_time_the_target_gives()
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(
            host,
            new SshTunnelLimits { Request = TimeSpan.FromMilliseconds(1) }
        );
        await using var tunnel = await OpenAsync(connection, "proxy", echo.Address);

        using var client = await ReachAsync(tunnel);
        await EndedAsync(client);

        Assert.False(tunnel.Stopped.IsCancellationRequested);
    }

    [Fact]
    public async Task An_address_in_use_is_reported()
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        var used = new DnsEndPoint("127.0.0.1", echo.Address.Port);

        var local = await Assert.ThrowsAsync<SshException>(() =>
            connection.OpenLocalTunnelAsync(used, echo.Address, CancellationToken.None)
        );
        var proxy = await Assert.ThrowsAsync<SshException>(() =>
            connection.OpenProxyTunnelAsync(used, CancellationToken.None)
        );

        Assert.Equal(
            (SshFailure.AddressUnavailable, SshFailure.AddressUnavailable),
            (local.Failure, proxy.Failure)
        );
    }

    [Fact]
    public async Task A_disposed_tunnel_frees_its_address()
    {
        await using var echo = new EchoServer();
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        var tunnel = await OpenAsync(connection, "local", echo.Address);
        var address = new DnsEndPoint("127.0.0.1", PortOf(tunnel));
        await tunnel.DisposeAsync();

        await using var again = await connection.OpenLocalTunnelAsync(
            address,
            echo.Address,
            CancellationToken.None
        );

        Assert.Equal([new IPEndPoint(IPAddress.Loopback, address.Port)], again.Listening);
    }

    [Fact]
    public async Task A_host_that_does_not_listen_is_reported()
    {
        await using var host = CreateHost(
            new HostBehavior { Password = "right", RefuseListening = true }
        );
        await using var connection = await ConnectAsync(host);

        var e = await Assert.ThrowsAsync<SshException>(() =>
            OpenAsync(connection, "remote", new DnsEndPoint("127.0.0.1", 1))
        );

        Assert.Equal(SshFailure.RequestRefused, e.Failure);
    }

    /// <summary>A request, and what the proxy answers before it closes the connection.</summary>
    [Theory]
    [InlineData("05 01 02", "05 FF")]
    [InlineData("05 01 00 05 02 00 01 7F 00 00 01 00 50", "05 00 05 07 00 01 00 00 00 00 00 00")]
    [InlineData("05 01 00 05 01 00 09", "05 00 05 08 00 01 00 00 00 00 00 00")]
    [InlineData("04 02 00 50 7F 00 00 01 00", "00 5B 00 00 00 00 00 00")]
    [InlineData("04 01 00 50 00 00 00 01 00 00", "00 5B 00 00 00 00 00 00")]
    [InlineData("06", "")]
    public async Task The_proxy_refuses_what_it_does_not_support(string request, string answer)
    {
        await using var host = CreateHost();
        await using var connection = await ConnectAsync(host);
        await using var tunnel = await connection.OpenProxyTunnelAsync(
            AnyPort,
            CancellationToken.None
        );
        using var client = await ReachAsync(tunnel);
        var stream = client.GetStream();
        await stream.WriteAsync(
            Convert.FromHexString(request.Replace(" ", "")),
            CancellationToken.None
        );

        var expected = Convert.FromHexString(answer.Replace(" ", ""));
        var received = new byte[expected.Length];
        await stream.ReadExactlyAsync(received, CancellationToken.None).AsTask().Bounded();

        Assert.Equal(expected, received);
        await EndedAsync(client);
    }
}
