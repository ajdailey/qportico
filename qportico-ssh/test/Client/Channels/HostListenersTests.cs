using System.Net;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;
using static QPortico.Ssh.Tests.Client.Channels.HostTunnel;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>Remote tunnels at one address or port, one after the other and side by side.</summary>
public sealed class HostListenersTests
{
    /// <summary>
    /// A connection to the closed tunnel is under way when the host reads the stop. Its client must not talk to
    /// another service.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_connection_of_a_closed_tunnel_reaches_no_other_target(bool isCanceled)
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        ISshTunnel second;
        if (isCanceled)
        {
            await CancelAsync(scene, 4_000, "first");
            var opening = AskAsync(scene, 4_000, "second");
            await ReadListenAsync(scene, "tcpip-forward", 4_000, wantReply: true, "second");
            await scene.Host.SendAsync([MessageType.RequestSuccess]);
            await scene.Host.SendAsync([MessageType.RequestSuccess]);
            second = await opening.Bounded();
        }
        else
        {
            var first = await OpenAsync(scene, address: "first");
            second = await OpenAsync(scene, address: "second");
            await first.DisposeAsync().AsTask().Bounded();
        }

        await ConnectAsync(scene, 7, "first");

        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false, "first");
        Assert.Equal(7u, await ReadRefusalAsync(scene, ChannelOpenFailure.Prohibited));
        Assert.Equal(0, target.Count);
        await ConnectAsync(scene, 8, "second");
        await ReadConfirmationAsync(scene, 8);
        await second.DisposeAsync();
    }

    /// <summary>The host would read the stop of the first request after the second one.</summary>
    [Fact]
    public async Task An_address_is_refused_while_a_canceled_request_for_it_has_no_answer()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await CancelAsync(scene, 4_000, Address);

        await ChannelScene.LostAsync(AskAsync(scene, 4_000), SshFailure.RequestRefused);
        await using var other = await AnsweredAsync(4_001);
        // That was the answer to the first request.
        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false);
        await using var again = await OpenAsync(scene);

        async Task<ISshTunnel> AnsweredAsync(int port)
        {
            var opening = AskAsync(scene, port);
            await ReadListenAsync(scene, "tcpip-forward", port, wantReply: true);
            await scene.Host.SendAsync([MessageType.RequestSuccess]);
            await scene.Host.SendAsync([MessageType.RequestSuccess]);
            return await opening.Bounded();
        }
    }

    /// <summary>Either could be given up after the second is sent, and its stop would end the other tunnel.</summary>
    [Fact]
    public async Task An_address_is_refused_while_another_request_for_it_is_under_way()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        using var cancel = new CancellationTokenSource();
        var first = AskAsync(scene, 4_000, cancel: cancel.Token);
        await ReadListenAsync(scene, "tcpip-forward", 4_000, wantReply: true);

        await ChannelScene.LostAsync(AskAsync(scene, 4_000), SshFailure.RequestRefused);
        var other = AskAsync(scene, 4_000, "second");
        await ReadListenAsync(scene, "tcpip-forward", 4_000, wantReply: true, "second");

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.Bounded());
        await scene.Host.SendAsync([MessageType.RequestSuccess]);
        await scene.Host.SendAsync([MessageType.RequestSuccess]);
        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false);
        await using var tunnel = await other.Bounded();
        await using var again = await OpenAsync(scene);
    }

    /// <summary>
    /// The host names the address in its own way, and the port had another tunnel. Without a line in the log, the
    /// tunnel would look open and refuse everything.
    /// </summary>
    [Fact]
    public async Task A_tunnel_that_refuses_a_name_of_the_host_says_so_once()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await (await OpenAsync(scene, address: "localhost")).DisposeAsync();
        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false, "localhost");
        for (var round = 1; round <= 2; round++)
        {
            await using (await OpenAsync(scene, address: "0.0.0.0"))
            {
                for (var i = 0; i < 3; i++)
                {
                    await ConnectAsync(scene, 7, "a\r\nINFO forged\e[2J");
                    Assert.Equal(7u, await ReadRefusalAsync(scene, ChannelOpenFailure.Prohibited));
                }
            }
            await ReadListenAsync(
                scene,
                "cancel-tcpip-forward",
                4_000,
                wantReply: false,
                "0.0.0.0"
            );

            Assert.Equal(round, scene.Log.Warnings.Count);
        }

        Assert.All(scene.Log.Warnings, line =>
        {
            Assert.Contains("0.0.0.0:4000", line, StringComparison.Ordinal);
            Assert.Contains("forged", line, StringComparison.Ordinal);
            Assert.DoesNotContain(line, char.IsControl);
        });
        Assert.Equal(0, target.Count);
    }

    /// <summary>RFC 4254 Sec 7.1 has the empty name for all addresses. Hosts name the address of a connection as they like.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("192.0.2.1")]
    public async Task Every_address_of_the_host_is_asked_for_by_the_empty_name(string named)
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await (await OpenEveryAsync()).DisposeAsync();
        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false, "");
        await using var tunnel = await OpenEveryAsync();

        await ConnectAsync(scene, 7, named);

        await ReadConfirmationAsync(scene, 7);
        Assert.Equal([new DnsEndPoint(SshListen.Every, 4_000)], tunnel.Listening);

        async Task<ISshTunnel> OpenEveryAsync()
        {
            var opening = AskAsync(scene, 4_000, SshListen.Every);
            await ReadListenAsync(scene, "tcpip-forward", 4_000, wantReply: true, "");
            await scene.Host.SendAsync([MessageType.RequestSuccess]);
            return await opening.Bounded();
        }
    }

    /// <summary>A refusal has no stop.</summary>
    [Fact]
    public async Task An_address_is_free_once_the_host_has_refused_the_canceled_request()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await CancelAsync(scene, 4_000, Address);
        await scene.Host.SendAsync([MessageType.RequestFailure]);
        // Its channel is opened after the refusal was read.
        await scene.StartAsync();

        await using var tunnel = await OpenAsync(scene);

        await ConnectAsync(scene, 7);
        await ReadConfirmationAsync(scene, 7);
    }

    /// <summary>The host picks another port for each.</summary>
    [Fact]
    public async Task Port_0_can_be_asked_for_again_at_once()
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        await CancelAsync(scene, 0, Address);
        var second = AskAsync(scene, 0);
        await ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);

        await AgreeAsync(scene, 4_000);
        await AgreeAsync(scene, 4_001);

        await using var tunnel = await second.Bounded();
        await ReadListenAsync(scene, "cancel-tcpip-forward", 4_000, wantReply: false);
        Assert.Equal(4_001, TunnelClient.PortOf(tunnel));
    }

    /// <summary>Asks for an address and gives up before the host answers.</summary>
    private static async Task CancelAsync(ChannelScene scene, int port, string address)
    {
        using var cancel = new CancellationTokenSource();
        var opening = AskAsync(scene, port, address, cancel.Token);
        await ReadListenAsync(scene, "tcpip-forward", port, wantReply: true, address);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening.Bounded());
    }
}
