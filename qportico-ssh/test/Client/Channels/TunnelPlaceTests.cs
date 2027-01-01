using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>Who keeps a place in a tunnel, and who loses it to the next one.</summary>
public sealed class TunnelPlaceTests
{
    private static readonly DnsEndPoint _target = new("target", 5);

    /// <summary>
    /// A program that has closed its socket looks like one that waits for a slow answer. So the end costs nothing
    /// while there is room.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_full_tunnel_ends_the_half_closed_connection_that_is_silent_longest(
        bool firstGetsData
    )
    {
        var time = new ManualTime();
        await using var scene = await CreateAsync(3, time);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, "local", _target);
        // Before the others: once their EOF is out, its dial is over too, which the clock would end after 120 s.
        using var open = await TunnelClient.ReachAsync(tunnel);
        await scene.AcceptAsync();
        using var first = await TunnelClient.ReachAsync(tunnel);
        var firstStream = first.GetStream();
        var firstNumber = await scene.AcceptAsync();
        using var second = await TunnelClient.ReachAsync(tunnel);
        var secondStream = second.GetStream();
        var secondNumber = await scene.AcceptAsync();
        await HalfCloseAsync(first, firstNumber);
        time.Advance(TimeSpan.FromMinutes(1));
        await HalfCloseAsync(second, secondNumber);
        // New keys are not due yet.
        time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(3, ((Tunnel)tunnel).Open);
        if (firstGetsData)
        {
            // The relay has noted the first byte before it reads the second.
            for (var i = 0; i < 2; i++)
            {
                await scene.SendDataAsync(firstNumber, [1]);
                await firstStream.ReadExactlyAsync(new byte[1], CancellationToken.None);
            }
        }

        using var next = await TunnelClient.ReachAsync(tunnel);

        var ended = firstGetsData ? secondNumber : firstNumber;
        await scene.ReadAsync(MessageType.ChannelClose, ended);
        await scene.AcceptAsync();
        Assert.Equal(3, ((Tunnel)tunnel).Open);
        await TunnelClient.EndedAsync(firstGetsData ? secondStream : firstStream);
        Assert.Contains("the most it takes", Assert.Single(scene.Log.Warnings));

        async Task HalfCloseAsync(TcpClient client, uint number)
        {
            client.Client.Shutdown(SocketShutdown.Send);
            await scene.ReadAsync(MessageType.ChannelEof, number);
        }
    }

    /// <summary>The host takes no more data, so our <c>EOF</c> never goes out.</summary>
    [Fact]
    public async Task A_closed_client_whose_data_the_host_does_not_take_gives_way()
    {
        var time = new ManualTime();
        await using var scene = await CreateAsync(1, time);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, "local", _target);
        var client = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.AcceptAsync(window: 1);
        await client.GetStream().WriteAsync(new byte[2], CancellationToken.None);
        client.Dispose();
        await scene.ReadDataAsync(number);

        await TunnelClient.ReplaceAsync(tunnel, time, () =>
            scene.ReadAsync(MessageType.ChannelClose, number)
        );
        await scene.ReadOpenAsync();
    }

    /// <summary>One that waits for a proxy has no use for the connection once it has gone.</summary>
    [Theory]
    [InlineData("proxy", true)]
    [InlineData("proxy", false)]
    [InlineData("local", true)]
    public async Task A_client_that_leaves_during_the_dial_frees_its_place(string kind, bool resets)
    {
        var time = new ManualTime();
        await using var scene = await CreateAsync(1, time);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, kind, _target);
        using var client = await TunnelClient.AskAsync(tunnel, kind, _target);
        var number = await scene.ReadOpenAsync();

        if (kind == "proxy")
        {
            // Closing a socket with unread data resets it.
            await client.GetStream().ReadExactlyAsync(new byte[2], CancellationToken.None);
        }
        client.Client.LingerState = new LingerOption(resets, 0);
        client.Client.Close();

        await Wait.Until(() => ((Tunnel)tunnel).Open == 0);
        await scene.ConfirmAsync(number);
        await scene.ReadAsync(MessageType.ChannelClose, number);
        Assert.Contains(scene.Log.Lines, line => line.Contains("left while the host"));
    }

    /// <summary>The target can speak first, to a client that sends nothing.</summary>
    [Fact]
    public async Task A_client_that_ends_its_data_during_the_dial_gets_the_answer()
    {
        await using var scene = await CreateAsync(1);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, "local", _target);
        using var client = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.ReadOpenAsync();
        var stream = client.GetStream();
        client.Client.Shutdown(SocketShutdown.Send);

        await scene.ConfirmAsync(number);
        await scene.ReadAsync(MessageType.ChannelEof, number);
        await scene.SendDataAsync(number, [7]);
        await scene.SendAsync(MessageType.ChannelEof, number);

        var received = new byte[2];
        Assert.Equal(1, await stream.ReadAsync(received, CancellationToken.None));
        Assert.Equal(7, received[0]);
    }

    /// <summary>It can have closed, too, so it gives way while the host still connects.</summary>
    [Fact]
    public async Task A_client_that_ended_its_data_during_the_dial_gives_way()
    {
        var time = new ManualTime();
        await using var scene = await CreateAsync(2, time);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, "local", _target);
        using var client = await TunnelClient.ReachAsync(tunnel);
        await scene.ReadOpenAsync();
        using var other = await TunnelClient.ReachAsync(tunnel);
        await scene.ReadOpenAsync();
        var stream = client.GetStream();
        client.Client.Shutdown(SocketShutdown.Send);

        // Before the dial is over, which takes at most 120 s.
        await TunnelClient.FallSilentAsync(tunnel, time);
        using var next = await TunnelClient.ReachAsync(tunnel);

        await scene.ReadOpenAsync();
        await TunnelClient.ResetAsync(
            stream.ReadAsync(new byte[1], CancellationToken.None).AsTask()
        );
    }

    /// <summary>The watch over a client takes nothing of what it sends.</summary>
    [Theory]
    [InlineData("local")]
    [InlineData("proxy")]
    public async Task Data_sent_during_the_dial_arrives_whole(string kind)
    {
        await using var scene = await CreateAsync(1);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, kind, _target);
        using var client = await TunnelClient.AskAsync(tunnel, kind, _target);
        await client.GetStream().WriteAsync(new byte[] { 1, 2, 3 }, CancellationToken.None);
        client.Client.Shutdown(SocketShutdown.Send);

        var number = await scene.AcceptAsync();

        Assert.Equal([1, 2, 3], await scene.ReadDataAsync(number));
        await scene.ReadAsync(MessageType.ChannelEof, number);
    }

    /// <summary>
    /// The client can have gone: while the host takes no data, nobody reads the client, and nobody sees its end.
    /// </summary>
    [Theory]
    [InlineData("local", true)]
    [InlineData("local", false)]
    [InlineData("proxy", true)]
    [InlineData("proxy", false)]
    public async Task A_client_whose_data_waits_for_the_host_gives_way(string kind, bool resets)
    {
        var time = new ManualTime();
        await using var scene = await CreateAsync(2, time);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, kind, _target);
        using var idle = await TunnelClient.AskAsync(tunnel, kind, _target);
        var idleNumber = await scene.AcceptAsync();
        using var client = await TunnelClient.AskAsync(tunnel, kind, _target);
        var number = await scene.AcceptAsync(window: 1);
        if (kind == "proxy")
        {
            await client.GetStream().ReadExactlyAsync(new byte[12], CancellationToken.None);
        }
        // The host takes the first byte. The second fills the channel, so the next write waits.
        await client.GetStream().WriteAsync(new byte[2], CancellationToken.None);
        await scene.ReadDataAsync(number);
        await Wait.Until(() => !IsStuck());
        await client.GetStream().WriteAsync(new byte[100_000], CancellationToken.None);
        // Before the client ends: Windows drops at a reset what nobody has read, and the tunnel would see the end.
        await Wait.Until(IsStuck);
        client.Client.LingerState = new LingerOption(resets, 0);
        client.Client.Close();

        await TunnelClient.ReplaceAsync(tunnel, time, () =>
            scene.ReadAsync(MessageType.ChannelClose, number)
        );

        await Wait.Until(() =>
            scene.Log.Lines.Any(line => line.Contains("one side did not take its data"))
        );
        if (kind == "local")
        {
            // The new client's.
            await scene.ReadOpenAsync();
        }
        // The one that is open and quiet has stayed.
        await idle.GetStream().WriteAsync(new byte[] { 1 }, CancellationToken.None);
        Assert.Equal([1], await scene.ReadDataAsync(idleNumber));

        bool IsStuck() => ((Tunnel)tunnel).Places.Any(each => each.SilentSince is not null);
    }

    /// <summary>A program that ends its data and reads a long answer is no program that has gone.</summary>
    [Fact]
    public async Task A_half_closed_connection_in_which_data_moves_is_not_cut()
    {
        var time = new ManualTime();
        var shortOf = Tunnel.LeastSilence - TimeSpan.FromTicks(1);
        await using var scene = await CreateAsync(1, time);
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, "local", _target);
        using var client = await TunnelClient.ReachAsync(tunnel);
        var stream = client.GetStream();
        var number = await scene.AcceptAsync();
        client.Client.Shutdown(SocketShutdown.Send);
        await scene.ReadAsync(MessageType.ChannelEof, number);
        for (var i = 0; i < 3; i++)
        {
            time.Advance(shortOf);
            await TunnelClient.RefusedAsync(tunnel, "local", _target);

            await scene.SendDataAsync(number, [1]);
            await stream.ReadExactlyAsync(new byte[1], CancellationToken.None);
        }
        Assert.DoesNotContain(scene.Log.Lines, line => line.Contains("ended a connection"));
        var reset = TunnelClient.ResetAsync(
            stream.ReadAsync(new byte[1], CancellationToken.None).AsTask()
        );

        await TunnelClient.ReplaceAsync(tunnel, time, () =>
            scene.ReadAsync(MessageType.ChannelClose, number)
        );

        await reset;
        await Wait.Until(() =>
            scene.Log.Lines.Any(line =>
                line.Contains("one side had ended its data, and nothing had moved for")
            )
        );
    }

    private static Task<ChannelScene> CreateAsync(int most, TimeProvider? time = null) =>
        ChannelScene.CreateAsync(
            ChannelScene.Target with
            {
                Tunnels = new SshTunnelLimits { Connections = most },
            },
            time
        );
}
