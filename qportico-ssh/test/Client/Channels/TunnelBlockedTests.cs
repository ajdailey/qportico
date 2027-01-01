using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// Channels we have given up and the host still holds: it has not answered the request for them, or does not close
/// them. They count against their tunnel only.
/// </summary>
public sealed class TunnelBlockedTests
{
    private const int _places = 4;

    /// <summary>A number of its own, so that a smaller bound fails here.</summary>
    private const int _most = _places + 512;

    private static readonly DnsEndPoint _target = new("target", 5);

    /// <summary>
    /// The host connects to a silent address for longer than we wait. Programs that leave at once must not shut the
    /// tunnel as soon as they are as many as its places.
    /// </summary>
    [Fact]
    public async Task Dials_the_host_does_not_answer_fill_their_tunnel_only()
    {
        await using var scene = await CreateAsync(TimeProvider.System);
        var (command, _) = await scene.StartAsync();
        await using var tunnel = await OpenAsync(scene, "proxy");
        await using var other = await OpenAsync(scene, "proxy");
        var numbers = new List<uint>();
        for (var i = 0; i < _most; i++)
        {
            numbers.Add(await LeaveAsync());
            if (i == 2 * _places)
            {
                // More have left than the tunnel has places, and it still serves.
                using var served = await TunnelClient.AskAsync(tunnel, "proxy", _target);
                var number = await scene.AcceptAsync();
                await served.GetStream().ReadExactlyAsync(new byte[12], CancellationToken.None);
                await scene.SendAsync(MessageType.ChannelClose, number);
                await scene.ReadAsync(MessageType.ChannelClose, number);
            }
        }
        Assert.Empty(scene.Log.Warnings);

        await CheckBlockedAsync(scene, tunnel, "proxy");
        using var client = await TunnelClient.AskAsync(other, "proxy", _target);
        await scene.AcceptAsync();

        // Each kind of answer frees one.
        await scene.ConfirmAsync(numbers[0]);
        await scene.ReadAsync(MessageType.ChannelClose, numbers[0]);
        await scene.SendAsync(MessageType.ChannelClose, numbers[0]);
        await scene.SendAsync(
            (ref writer) => new ChannelOpenFailure(numbers[1], 2, "").Write(ref writer)
        );
        // It arrives after the refusal.
        await scene.StartAsync();
        await LeaveAsync();
        await LeaveAsync();
        using (await TunnelClient.DialAsync(tunnel, "proxy", _target, refused: true)) { }
        Assert.False(scene.Connection.Closed.IsCancellationRequested);
        await command.DisposeAsync();

        async Task<uint> LeaveAsync()
        {
            uint number;
            using (await TunnelClient.AskAsync(tunnel, "proxy", _target))
            {
                number = await scene.ReadOpenAsync();
            }
            await Wait.Until(() => ((Tunnel)tunnel).Open == 0);
            return number;
        }
    }

    /// <summary>Clients of one remote tunnel, whose target does not answer, must not shut the others.</summary>
    [Fact]
    public async Task Connections_that_wait_for_a_target_fill_their_tunnel_only()
    {
        await using var target = new FakeTarget { Waits = true };
        await using var scene = await target.CreateAsync();
        await using var tunnel = await HostTunnel.OpenAsync(scene);
        await using var other = await HostTunnel.OpenAsync(scene, 4_001);
        for (var i = 0; i < 64; i++)
        {
            await HostTunnel.ConnectAsync(scene, 1);
        }
        for (var i = 0; i < 2; i++)
        {
            await HostTunnel.ConnectAsync(scene, 2);
            Assert.Equal(
                2u,
                await HostTunnel.ReadRefusalAsync(scene, ChannelOpenFailure.ResourceShortage)
            );
        }
        Assert.Contains("4000 refuses", Assert.Single(scene.Log.Warnings));

        // Each attempt runs on its own, so the last is the other tunnel's only when all of these have come.
        await target.AttemptsAsync(64);

        await HostTunnel.ConnectAsync(scene, 3, port: 4_001);

        target.Reach((await target.AttemptsAsync(65))[64]);
        await HostTunnel.ReadConfirmationAsync(scene, 3);
    }

    /// <summary>A real server keeps a channel for a target that does not take its data.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Channels_the_host_does_not_close_fill_their_tunnel_only(bool areCut)
    {
        var time = new ManualTime();
        await using var scene = await CreateAsync(time);
        await using var tunnel = await OpenAsync(scene, "local");
        await using var other = await OpenAsync(scene, "local");
        var numbers = new Queue<uint>();
        var clients = new List<TcpClient>();
        try
        {
            for (var i = 0; i < _most; i++)
            {
                if (areCut && i >= _places)
                {
                    await TunnelClient.FallSilentAsync(tunnel, time, _places);
                }
                var client = await TunnelClient.ReachAsync(tunnel);
                clients.Add(client);
                if (areCut && i >= _places)
                {
                    await scene.ReadAsync(MessageType.ChannelClose, numbers.ElementAt(i - _places));
                }
                var number = await scene.AcceptAsync();
                numbers.Enqueue(number);
                if (areCut)
                {
                    client.Client.Shutdown(SocketShutdown.Send);
                    await scene.ReadAsync(MessageType.ChannelEof, number);
                    // The next one has been silent for less time.
                    time.Advance(TimeSpan.FromSeconds(1));
                }
                else
                {
                    client.Client.LingerState = new LingerOption(true, 0);
                    client.Client.Close();
                    await scene.ReadAsync(MessageType.ChannelClose, number);
                    await Wait.Until(() => ((Tunnel)tunnel).Open == 0);
                }
            }
            for (var i = 0; areCut && i < _places; i++)
            {
                clients[^(i + 1)].Client.LingerState = new LingerOption(true, 0);
                clients[^(i + 1)].Client.Close();
            }
            if (areCut)
            {
                // The last ones are half closed, and only a write to them would show the reset.
                foreach (var number in numbers.TakeLast(_places))
                {
                    await scene.SendAsync(MessageType.ChannelEof, number);
                    await scene.ReadAsync(MessageType.ChannelClose, number);
                }
                await Wait.Until(() => ((Tunnel)tunnel).Open == 0);
            }

            await CheckBlockedAsync(scene, tunnel, "local");
            await scene.StartAsync();
            using var elsewhere = await TunnelClient.ReachAsync(other);
            await scene.AcceptAsync();

            await scene.SendAsync(MessageType.ChannelClose, numbers.Peek());
            // It arrives after the end.
            await scene.StartAsync();
            using var next = await TunnelClient.ReachAsync(tunnel);
            await scene.AcceptAsync();
        }
        finally
        {
            clients.ForEach(client => client.Dispose());
        }
    }

    /// <summary>The bound of <see cref="ChannelTable.MostHeld"/> over many tunnels.</summary>
    [Fact]
    public async Task Channels_of_all_tunnels_leave_room_for_programs_and_the_agent()
    {
        await using var open = await OpenLink.CreateAsync();
        var table = new ChannelTable(new SendLoop(open.Link));
        var type = new OwnRequest("direct-tcpip", default);
        for (var i = 0; i < ChannelTable.MostHeld; i++)
        {
            GiveUp(table.Open(1, null, type, new TunnelChannels(1)));
        }

        Assert.Throws<TunnelBlockedException>(() =>
            table.Open(1, null, type, new TunnelChannels(1))
        );
        GiveUp(table.Open(1, (_, _) => { }));
        var question = new ChannelOpen
        {
            Type = ForwardedAgent.ChannelType,
            Sender = 7,
            Window = 1,
            MaximumPacket = 1,
        };
        Assert.NotNull(table.Ask(question, 1, null));

        static void GiveUp(Channel channel)
        {
            Assert.Equal(MessageType.ChannelOpen, channel.TakeShort()?.Type);
            channel.Dispose();
        }
    }

    /// <summary>The next client is refused, and the first of several gives a warning.</summary>
    private static async Task CheckBlockedAsync(ChannelScene scene, ISshTunnel tunnel, string kind)
    {
        for (var i = 0; i < 3; i++)
        {
            await TunnelClient.RefusedAsync(tunnel, kind, _target);
        }
        await Wait.Until(() =>
            scene.Log.Warnings.Any(each => each.Contains("refuses connections"))
        );
        await Wait.Until(() => ((Tunnel)tunnel).Open == 0);
        // A tunnel that had to cut connections has warned that it was full.
        var line = Assert.Single(scene.Log.Warnings, each => each.Contains("refuses connections"));
        Assert.Contains($"{tunnel.Listening[0]} refuses", line, StringComparison.Ordinal);
        Assert.Contains($"still holds {_most} connections", line, StringComparison.Ordinal);
    }

    private static Task<ISshTunnel> OpenAsync(ChannelScene scene, string kind) =>
        TunnelClient.OpenAsync(scene.Connection, kind, _target);

    /// <summary>The cuts take hours of the clock, in which no new keys are due.</summary>
    private static Task<ChannelScene> CreateAsync(TimeProvider time) =>
        ChannelScene.CreateAsync(
            ChannelScene.Target with
            {
                Tunnels = new SshTunnelLimits { Connections = _places },
            },
            time,
            new RekeyPolicy(time) { MostTime = TimeSpan.FromDays(1) }
        );
}
