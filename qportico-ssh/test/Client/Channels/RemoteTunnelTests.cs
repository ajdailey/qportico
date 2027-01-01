using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;
using static QPortico.Ssh.Tests.Client.Channels.HostTunnel;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>The host listens for us, and opens channels when it likes.</summary>
public sealed class RemoteTunnelTests
{
    private const string _address = HostTunnel.Address;

    /// <summary>The host sends both messages at once.</summary>
    [Fact]
    public async Task The_first_connection_can_follow_the_agreement_at_once()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        var opening = AskAsync(scene, 0);
        await ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);

        await AgreeAsync(scene, 4_000);
        await ConnectAsync(scene, 7, port: 4_000);

        var number = await ReadConfirmationAsync(scene, 7);
        await using var tunnel = await opening.Bounded();
        Assert.Equal([new DnsEndPoint(_address, 4_000)], tunnel.Listening);
        await scene.SendDataAsync(number, [1, 2]);
        await scene.SendAsync(MessageType.ChannelEof, number);
        using var link = await target.NextAsync();
        await link.WritingEnded.Bounded();
        Assert.Equal([1, 2], link.Taken);
        link.Send([3]);
        link.End();
        Assert.Equal(
            [3],
            ChannelData.Parse(await scene.Host.ReadAsync(MessageType.ChannelData)).Data.ToArray()
        );
        await ReadSignalAsync(scene, MessageType.ChannelEof, 7);
        await ReadSignalAsync(scene, MessageType.ChannelClose, 7);
    }

    /// <summary>The host's client learns whether the target is reached.</summary>
    [Fact]
    public async Task The_channel_opens_when_the_target_is_reached()
    {
        await using var target = new FakeTarget { Waits = true };
        await using var scene = await target.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        await ConnectAsync(scene, 7);
        await ConnectAsync(scene, 8);
        await ConnectAsync(scene, 9);
        var attempts = await target.AttemptsAsync(3);

        attempts[1].SetException(new SocketException());
        await ReadRefusalAsync(scene, ChannelOpenFailure.ConnectFailed);
        target.Reach(attempts[0]);
        await scene.Host.ReadAsync(MessageType.ChannelOpenConfirmation);
        attempts[2].SetException(new IOException("a\r\nINFO forged"));
        await ReadRefusalAsync(scene, ChannelOpenFailure.ConnectFailed);
        await Wait.Until(() => scene.Log.Lines.Any(line => line.Contains("forged")));
        Assert.All(scene.Log.Lines, line => Assert.DoesNotContain(line, char.IsControl));

        Assert.False(tunnel.Stopped.IsCancellationRequested);
    }

    [Fact]
    public async Task A_target_that_stays_silent_is_given_up_after_30_s()
    {
        var time = new ManualTime();
        await using var target = new FakeTarget { Waits = true };
        await using var scene = await target.CreateAsync(time: time);
        await using var tunnel = await OpenAsync(scene);
        await ConnectAsync(scene, 7);
        await target.AttemptsAsync(1);
        await time.DueIn(TunnelSet.ReachLimit).Bounded();

        time.Advance(TunnelSet.ReachLimit);

        Assert.Equal(7u, await ReadRefusalAsync(scene, ChannelOpenFailure.ConnectFailed));
    }

    /// <summary>One listener at the port: some hosts name the address in another way.</summary>
    [Theory]
    [InlineData(_address, 4_000, true)]
    [InlineData("other", 4_000, true)]
    [InlineData(_address, 4_001, false)]
    [InlineData(_address, 0, false)]
    public async Task Only_an_address_we_asked_for_opens(string address, int port, bool opens)
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await using var tunnel = await OpenAsync(scene);

        await ConnectAsync(scene, 7, address, port);

        if (opens)
        {
            await ReadConfirmationAsync(scene, 7);
        }
        else
        {
            Assert.Equal(7u, await ReadRefusalAsync(scene, ChannelOpenFailure.Prohibited));
            Assert.Equal(0, target.Count);
        }
    }

    /// <summary>With two at one port, only the exact address tells which tunnel is meant.</summary>
    [Fact]
    public async Task An_address_that_fits_two_tunnels_opens_neither()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await using var first = await OpenAsync(scene);
        await using var second = await OpenAsync(scene, address: "second");

        await ConnectAsync(scene, 7, "other");
        Assert.Equal(7u, await ReadRefusalAsync(scene, ChannelOpenFailure.Prohibited));
        await ConnectAsync(scene, 8, "second");
        await ReadConfirmationAsync(scene, 8);
    }

    [Fact]
    public async Task A_closed_tunnel_stops_the_host_and_opens_nothing_more()
    {
        await using var target = new FakeTarget { Waits = true };
        await using var scene = await target.CreateAsync();
        var tunnel = await OpenAsync(scene);
        await ConnectAsync(scene, 7);
        await target.AttemptsAsync(1);

        await tunnel.DisposeAsync().AsTask().Bounded();

        var types = new[] { await scene.Host.ReadAnyAsync(), await scene.Host.ReadAnyAsync() };
        Assert.Equal(
            [MessageType.GlobalRequest, MessageType.ChannelOpenFailure],
            types.Select(message => message[0]).Order()
        );
        CheckListen(
            types.Single(message => message[0] == MessageType.GlobalRequest),
            "cancel-tcpip-forward",
            4_000,
            wantReply: false
        );
        await ConnectAsync(scene, 8);
        Assert.Equal(8u, await ReadRefusalAsync(scene, ChannelOpenFailure.Prohibited));
        Assert.Equal(1, target.Count);
    }

    [Fact]
    public async Task An_address_can_be_used_again()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        var first = await OpenAsync(scene);
        await first.DisposeAsync().AsTask().Bounded();
        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false);

        await using var second = await OpenAsync(scene);
        await ConnectAsync(scene, 7);

        await ReadConfirmationAsync(scene, 7);
    }

    /// <summary>The tunnel stops before it takes the connection, or just before the host has it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_connection_a_closed_tunnel_did_not_take_is_refused(bool isClosedFirst)
    {
        await using var open = await OpenLink.CreateAsync();
        var channels = new ChannelTable(new SendLoop(open.Link));
        using var listener = new HostListener(_address, 1, _ => { })
        {
            Channels = new TunnelChannels(1),
            Blocked = new BoundedLog(new TestLog(), TimeProvider.System),
        };
        var channel = Ask(channels);
        if (isClosedFirst)
        {
            listener.Dispose();
        }

        listener.Offer(channel);
        listener.Dispose();

        Assert.Equal(0, channels.Count);
        Assert.False(channel.IsAsked);
    }

    /// <summary>Whatever else happens to it.</summary>
    [Fact]
    public async Task A_channel_is_confirmed_only_when_it_is_accepted()
    {
        await using var open = await OpenLink.CreateAsync();
        var channel = Ask(new ChannelTable(new SendLoop(open.Link)));

        channel.CloseInput();
        Assert.Null(channel.TakeShort());
        channel.Accept();

        Assert.Equal(MessageType.ChannelOpenConfirmation, channel.TakeShort()?.Type);
        Assert.Equal(MessageType.ChannelEof, channel.TakeShort()?.Type);
    }

    [Fact]
    public async Task Too_many_that_wait_for_the_target_are_refused()
    {
        await using var target = new FakeTarget { Waits = true };
        await using var scene = await target.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        for (var i = 0; i < ChannelTable.MostAsked; i++)
        {
            await ConnectAsync(scene, (uint)i);
        }

        await ConnectAsync(scene, 99);

        Assert.Equal(99u, await ReadRefusalAsync(scene, ChannelOpenFailure.ResourceShortage));
        var attempts = await target.AttemptsAsync(ChannelTable.MostAsked);
        target.Reach(attempts[0]);
        await scene.Host.ReadAsync(MessageType.ChannelOpenConfirmation);
        await ConnectAsync(scene, 100);
        await target.AttemptsAsync(ChannelTable.MostAsked + 1);
    }

    [Fact]
    public async Task A_full_tunnel_refuses_and_says_why()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync(
            ChannelScene.Target with
            {
                Tunnels = new SshTunnelLimits { Connections = 2 },
            }
        );
        await using var tunnel = await OpenAsync(scene);
        await ConnectAsync(scene, 1);
        await ReadConfirmationAsync(scene, 1);
        await ConnectAsync(scene, 2);
        await ReadConfirmationAsync(scene, 2);

        await ConnectAsync(scene, 3);

        Assert.Equal(3u, await ReadRefusalAsync(scene, ChannelOpenFailure.ResourceShortage));
        Assert.Contains("has 2 open connections", Assert.Single(scene.Log.Warnings));
    }

    /// <summary>The host agrees after the caller has gone, so nobody could ever close it.</summary>
    [Fact]
    public async Task A_canceled_tunnel_is_stopped_when_the_host_agrees_later()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        using var cancel = new CancellationTokenSource();
        var opening = AskAsync(scene, 0, cancel: cancel.Token);
        await ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening.Bounded());

        await AgreeAsync(scene, 4_000);

        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false);
        await ConnectAsync(scene, 7);
        await ReadRefusalAsync(scene, ChannelOpenFailure.Prohibited);
    }

    [Fact]
    public async Task A_host_that_does_not_answer_is_late()
    {
        var time = new ManualTime();
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync(time: time);
        var opening = AskAsync(scene, 4_000);
        await time.DueIn(HostAnswer.Limit).Bounded();

        time.Advance(HostAnswer.Limit);

        await ChannelScene.LostAsync(opening, SshFailure.TimedOut);
    }

    [Theory]
    [InlineData("no port")]
    [InlineData("port 0")]
    [InlineData("port 65536")]
    [InlineData("the same port twice")]
    [InlineData("data before the answer")]
    [InlineData("no room")]
    [InlineData("damaged")]
    public async Task A_breach_ends_the_connection(string kind)
    {
        await using var target = new FakeTarget { Waits = true };
        await using var scene = await target.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        var second = AskAsync(scene, 0);
        await ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);

        switch (kind)
        {
            case "no port":
                await scene.Host.SendAsync([MessageType.RequestSuccess]);
                break;
            case "port 0":
                await AgreeAsync(scene, 0);
                break;
            case "port 65536":
                await AgreeAsync(scene, 65_536);
                break;
            case "the same port twice":
                await AgreeAsync(scene, 4_000);
                break;
            case "data before the answer":
                await ConnectAsync(scene, 7);
                // The host guesses the number we would give.
                await scene.SendDataAsync(0, [1]);
                break;
            case "no room":
                await ConnectAsync(scene, 7, most: 0);
                break;
            default:
                await ConnectAsync(scene, 7, damaged: true);
                break;
        }

        await scene.Connection.Closed.WaitAsync();
        await ChannelScene.LostAsync(second, SshFailure.Other);
        await tunnel.Stopped.WaitAsync();
    }

    /// <summary>The answers carry no name, only their order.</summary>
    [Fact]
    public async Task Answers_go_to_the_requests_in_their_order()
    {
        var time = new ManualTime();
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync(
            ChannelScene.Target with
            {
                KeepAlive = TimeSpan.FromSeconds(10),
            },
            time
        );
        var first = AskAsync(scene, 0);
        await ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);
        await time.DueIn(TimeSpan.FromSeconds(10)).Bounded();
        time.Advance(TimeSpan.FromSeconds(10));
        await scene.Host.ReadAsync(MessageType.GlobalRequest);
        var refused = AskAsync(scene, 0);
        await ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);
        var last = AskAsync(scene, 0);
        await ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);

        await AgreeAsync(scene, 1);
        await scene.Host.SendAsync([MessageType.RequestSuccess]);
        await scene.Host.SendAsync([MessageType.RequestFailure]);
        await AgreeAsync(scene, 4);

        await using var one = await first.Bounded();
        await using var four = await last.Bounded();
        await ChannelScene.LostAsync(refused, SshFailure.RequestRefused);
        Assert.Equal(1, TunnelClient.PortOf(one));
        Assert.Equal(4, TunnelClient.PortOf(four));
    }

    [Fact]
    public async Task The_65th_request_without_an_answer_fails_at_once()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        var waiting = Enumerable
            .Range(1, GlobalRequests.MostWaiting)
            .Select(port => AskAsync(scene, port))
            .ToList();

        // The second one is not refused as a repetition of the first, which was never sent.
        for (var i = 0; i < 2; i++)
        {
            var e = await ChannelScene.LostAsync(AskAsync(scene, 99), SshFailure.RequestRefused);
            Assert.Contains("too many requests", e.Message, StringComparison.Ordinal);
        }

        scene.Host.HangUp();
        foreach (var each in waiting)
        {
            await ChannelScene.LostAsync(each, SshFailure.ConnectionLost);
        }
        await ChannelScene.LostAsync(AskAsync(scene, 99), SshFailure.ConnectionLost);
    }

    /// <summary>Each opens, sends and closes; nothing of it stays.</summary>
    [Fact]
    public async Task Connections_one_after_the_other_leave_nothing()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await using var tunnel = await OpenAsync(scene);
        for (var i = 0; i < 3 * SendLoop.MostAnswers; i++)
        {
            await ConnectAsync(scene, 7);
            var number = await ReadConfirmationAsync(scene, 7);
            await scene.SendAsync(MessageType.ChannelClose, number);
            await ReadSignalAsync(scene, MessageType.ChannelClose, 7);
            using var link = await target.NextAsync();
            link.End();
        }
        Assert.False(scene.Connection.Closed.IsCancellationRequested);
    }

    /// <summary>
    /// A tunnel of the largest size the settings allow closes at once and the host confirms none of it yet. That must not count as a host that
    /// never closes.
    /// </summary>
    [Fact]
    public async Task Closing_the_largest_tunnel_does_not_end_the_connection()
    {
        const int most = 1_024;
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync(
            ChannelScene.Target with
            {
                Tunnels = new SshTunnelLimits { Connections = most },
            }
        );
        var tunnel = await OpenAsync(scene);
        for (var i = 0; i < most; i++)
        {
            await ConnectAsync(scene, (uint)i);
            await scene.Host.ReadAsync(MessageType.ChannelOpenConfirmation);
        }

        await tunnel.DisposeAsync().AsTask().Bounded();

        // The request to stop, and CLOSE for each.
        for (var i = 0; i < most + 1; i++)
        {
            await scene.Host.ReadAnyAsync();
        }
        await scene.StartAsync();
        Assert.All(target.Links, link => Assert.True(link.WasAborted));
    }

    /// <summary>The host holds channels it has opened itself. They count against their tunnel, too.</summary>
    [Fact]
    public async Task A_host_that_never_closes_its_channels_gets_no_more_in_this_tunnel()
    {
        const int places = 4;
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync(
            ChannelScene.Target with
            {
                Tunnels = new SshTunnelLimits { Connections = places },
            }
        );
        await using var tunnel = await OpenAsync(scene);
        await using var other = await OpenAsync(scene, 4_001);
        var number = 0u;
        for (var i = 0; i < places + TunnelChannels.Spare; i++)
        {
            await ConnectAsync(scene, 7);
            number = await ReadConfirmationAsync(scene, 7);
            using var link = await target.NextAsync();
            link.End(new IOException("mock"));
            await scene.Host.ReadAsync(MessageType.ChannelClose);
        }
        Assert.Empty(scene.Log.Warnings);

        for (var i = 0; i < 3; i++)
        {
            await ConnectAsync(scene, 8);
            Assert.Equal(8u, await ReadRefusalAsync(scene, ChannelOpenFailure.ResourceShortage));
        }

        Assert.Contains("4000 refuses", Assert.Single(scene.Log.Warnings));
        await ConnectAsync(scene, 9, port: 4_001);
        await ReadConfirmationAsync(scene, 9);
        await scene.SendAsync(MessageType.ChannelClose, number);
        await ConnectAsync(scene, 10);
        await ReadConfirmationAsync(scene, 10);
    }

    private static Channel Ask(ChannelTable channels) =>
        channels.Ask(
            new ChannelOpen
            {
                Type = "forwarded-tcpip",
                Sender = 7,
                Window = 1,
                MaximumPacket = 1,
            },
            ChannelLink.Window,
            new TunnelChannels(1)
        )!;
}
