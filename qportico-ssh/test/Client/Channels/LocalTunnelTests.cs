using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>What the host sees of a connection made to this computer.</summary>
public sealed class LocalTunnelTests
{
    private static readonly DnsEndPoint _target = new("target", 5);

    [Theory]
    [InlineData("local")]
    [InlineData("proxy")]
    [InlineData("proxy4")]
    [InlineData("proxy4a")]
    public async Task The_host_learns_the_target_and_the_program_that_connected(string kind)
    {
        var target = new DnsEndPoint("127.0.0.1", 5);
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, kind, target);
        using var client = await TunnelClient.AskAsync(tunnel, kind, target);
        var origin = (IPEndPoint)client.Client.LocalEndPoint!;

        var open = ChannelOpen.Parse(await scene.Host.ReadAsync(MessageType.ChannelOpen));

        Assert.Equal("direct-tcpip", open.Type);
        Assert.Equal(
            new ForwardedConnection("127.0.0.1", 5, "127.0.0.1", origin.Port),
            ForwardedConnection.Parse(open.Data)
        );
    }

    /// <summary>Our <c>EOF</c> is never left out, although both sides are done at once.</summary>
    [Fact]
    public async Task An_end_in_order_sends_EOF_and_then_CLOSE()
    {
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        using var client = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.AcceptAsync();
        await scene.SendDataAsync(number, [1, 2]);
        await scene.SendAsync(MessageType.ChannelEof, number);
        var received = new byte[3];
        await client.GetStream().ReadExactlyAsync(received.AsMemory(0, 2), CancellationToken.None);
        Assert.Equal(0, await client.GetStream().ReadAsync(received, CancellationToken.None));

        client.Client.Shutdown(SocketShutdown.Send);

        await scene.ReadAsync(MessageType.ChannelEof, number);
        await scene.ReadAsync(MessageType.ChannelClose, number);
    }

    /// <summary>The host takes the last byte only after both sides are done.</summary>
    [Fact]
    public async Task The_last_data_goes_out_before_the_end()
    {
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        using var client = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.AcceptAsync(window: 1);
        var stream = client.GetStream();
        await stream.WriteAsync(new byte[] { 1, 2 }, CancellationToken.None);
        client.Client.Shutdown(SocketShutdown.Send);
        Assert.Equal([1], await scene.ReadDataAsync(number));
        await scene.SendAsync(MessageType.ChannelEof, number);
        Assert.Equal(0, await stream.ReadAsync(new byte[1], CancellationToken.None));

        await scene.GrantAsync(number, 1);

        Assert.Equal([2], await scene.ReadDataAsync(number));
        await scene.ReadAsync(MessageType.ChannelEof, number);
        await scene.ReadAsync(MessageType.ChannelClose, number);
    }

    /// <summary>A reset must not look like the end of the data.</summary>
    [Fact]
    public async Task A_reset_sends_CLOSE_alone()
    {
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        using var client = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.AcceptAsync();

        client.Client.LingerState = new LingerOption(true, 0);
        client.Client.Close();

        await scene.ReadAsync(MessageType.ChannelClose, number);
    }

    /// <summary>Data was dropped, so <c>EOF</c> would say that the host has all of it.</summary>
    [Fact]
    public async Task A_write_that_was_cut_sends_CLOSE_alone()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync(window: 4);
        var writing = command.WriteAsync(new byte[5], CancellationToken.None).AsTask();
        Assert.Equal(4, (await scene.ReadDataAsync(number)).Length);
        command.CloseInput();

        await command.DisposeAsync();

        await Assert.ThrowsAsync<IOException>(() => writing.Bounded());
        await scene.ReadAsync(MessageType.ChannelClose, number);
    }

    /// <summary>The host closes while it still has to get data.</summary>
    [Fact]
    public async Task A_write_the_host_cut_sends_CLOSE_alone()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync(window: 4);
        var writing = command.WriteAsync(new byte[5], CancellationToken.None).AsTask();
        Assert.Equal(4, (await scene.ReadDataAsync(number)).Length);
        command.CloseInput();

        await scene.SendAsync(MessageType.ChannelClose, number);

        await scene.ReadAsync(MessageType.ChannelClose, number);
        await Assert.ThrowsAsync<IOException>(() => writing.Bounded());
        await command.DisposeAsync();
    }

    /// <summary>Error text has no meaning in a tunnel, and its window comes back.</summary>
    [Fact]
    public async Task Error_text_does_not_get_into_the_data()
    {
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        using var client = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.AcceptAsync();

        await scene.SendDataAsync(number, [1]);
        await scene.SendDataAsync(number, [2], ChannelData.ErrorOutput);
        await scene.SendDataAsync(number, [3]);

        var received = new byte[2];
        await client.GetStream().ReadExactlyAsync(received, CancellationToken.None);
        Assert.Equal([1, 3], received);
    }

    /// <summary>Whoever reaches the tunnel, or the host, could fill the log.</summary>
    [Fact]
    public async Task Failed_connections_fill_no_log()
    {
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        for (var i = 0; i < 110; i++)
        {
            var refused = TunnelClient.RefusedAsync(tunnel, "local", _target);
            var number = await scene.ReadOpenAsync();
            await scene.SendAsync(
                (ref writer) =>
                    new ChannelOpenFailure(number, 2, "a\r\nINFO forged\e[2J").Write(ref writer)
            );
            await refused;
        }

        // A client sees its end before the tunnel writes the line.
        await Wait.Until(() => scene.Log.Lines.Any(line => line.Contains("not logged")));
        var lines = scene.Log.Lines.Where(line => line.Contains("failed:")).ToList();
        Assert.Equal(BoundedLog.MostLines, lines.Count);
        Assert.All(lines, line => Assert.DoesNotContain(line, char.IsControl));
        Assert.Contains("not logged", lines[^1], StringComparison.Ordinal);
    }

    /// <summary>The programs of a connection have a limit of their own.</summary>
    [Fact]
    public async Task A_tunnel_takes_more_connections_than_there_can_be_programs()
    {
        const int many = 300;
        await using var scene = await ChannelScene.CreateAsync(
            ChannelScene.Target with
            {
                Tunnels = new SshTunnelLimits { Connections = many },
            }
        );
        await using var tunnel = await OpenAsync(scene);
        var clients = new List<TcpClient>();
        try
        {
            for (var i = 0; i < many; i++)
            {
                clients.Add(await TunnelClient.ReachAsync(tunnel));
                await scene.AcceptAsync();
            }
            await scene.StartAsync();
        }
        finally
        {
            clients.ForEach(client => client.Dispose());
        }
    }

    /// <summary>The host opens the channel after nobody wants it any more.</summary>
    [Fact]
    public async Task A_tunnel_that_closes_while_the_host_connects_closes_the_channel()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var tunnel = await OpenAsync(scene);
        using var client = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.ReadOpenAsync();

        await tunnel.DisposeAsync().AsTask().Bounded();
        await scene.ConfirmAsync(number);

        await scene.ReadAsync(MessageType.ChannelClose, number);
    }

    /// <summary>Checked before a message is made, which would end the connection.</summary>
    [Fact]
    public async Task A_name_that_does_not_fit_is_refused()
    {
        var name = new string('x', WireLimits.Text + 1);
        await using var scene = await ChannelScene.CreateAsync();
        await ChannelScene.LostAsync(
            scene.Connection.OpenRemoteTunnelAsync(
                new DnsEndPoint(name, 0),
                _target,
                CancellationToken.None
            ),
            SshFailure.RequestRefused
        );
        await using var tunnel = await scene.Connection.OpenLocalTunnelAsync(
            TunnelClient.AnyPort,
            new DnsEndPoint(name, 1),
            CancellationToken.None
        );

        await TunnelClient.RefusedAsync(tunnel, "local", _target);

        await scene.StartAsync();
    }

    /// <summary>The bound of <see cref="ChannelTable.MostClosing"/> is for programs only.</summary>
    [Fact]
    public async Task Programs_the_host_does_not_close_leave_the_tunnels_alone()
    {
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        for (var i = 0; i < ChannelTable.MostClosing; i++)
        {
            using var cancel = new CancellationTokenSource();
            var starting = scene.Connection.StartCommandAsync("run", cancel.Token);
            var number = await scene.ReadOpenAsync();
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting.Bounded());
            await scene.ConfirmAsync(number);
            await scene.ReadAsync(MessageType.ChannelClose, number);
        }

        using var client = await TunnelClient.ReachAsync(tunnel);

        await scene.AcceptAsync();
    }

    private static Task<ISshTunnel> OpenAsync(ChannelScene scene) =>
        scene.Connection.OpenLocalTunnelAsync(
            TunnelClient.AnyPort,
            _target,
            CancellationToken.None
        );
}
