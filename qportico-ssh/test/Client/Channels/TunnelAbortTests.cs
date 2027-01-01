using System.Net;
using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// The SSH connection breaks off. The programs at both ends of a tunnel must not take what they have for the whole.
/// </summary>
public sealed class TunnelAbortTests
{
    private static readonly DnsEndPoint _target = new("target", 5);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_the_middle_of_an_answer_the_client_sees_a_reset(bool halfCloses)
    {
        for (var i = 0; i < 10; i++)
        {
            await using var scene = await ChannelScene.CreateAsync();
            await using var tunnel = await TunnelClient.OpenAsync(
                scene.Connection,
                "local",
                _target
            );
            using var client = await TunnelClient.ReachAsync(tunnel);
            var stream = client.GetStream();
            var number = await scene.AcceptAsync();
            if (halfCloses)
            {
                client.Client.Shutdown(SocketShutdown.Send);
                await scene.ReadAsync(MessageType.ChannelEof, number);
            }
            await scene.SendDataAsync(number, [1]);
            await stream.ReadExactlyAsync(new byte[1], CancellationToken.None);
            var reset = TunnelClient.ResetAsync(
                stream.ReadAsync(new byte[1], CancellationToken.None).AsTask()
            );

            scene.Host.HangUp();

            await reset;
        }
    }

    [Fact]
    public async Task While_the_host_connects_the_client_sees_a_reset()
    {
        await using var scene = await ChannelScene.CreateAsync();
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, "local", _target);
        using var client = await TunnelClient.ReachAsync(tunnel);
        await scene.ReadOpenAsync();
        var reset = TunnelClient.ResetAsync(
            client.GetStream().ReadAsync(new byte[1], CancellationToken.None).AsTask()
        );

        scene.Host.HangUp();

        await reset;
    }

    /// <summary>An end in order would look like an empty answer.</summary>
    [Fact]
    public async Task A_refused_connection_and_one_too_many_see_a_reset()
    {
        await using var scene = await ChannelScene.CreateAsync(
            ChannelScene.Target with
            {
                Tunnels = new SshTunnelLimits { Connections = 1 },
            }
        );
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, "local", _target);
        using var refused = await TunnelClient.ReachAsync(tunnel);
        var number = await scene.ReadOpenAsync();
        using (var second = await TunnelClient.TryAskAsync(tunnel, "local", _target))
        {
            if (second is not null)
            {
                await TunnelClient.ResetAsync(
                    second.GetStream().ReadAsync(new byte[1], CancellationToken.None).AsTask()
                );
            }
        }
        var reset = TunnelClient.ResetAsync(
            refused.GetStream().ReadAsync(new byte[1], CancellationToken.None).AsTask()
        );

        await scene.SendAsync(
            (ref writer) => new ChannelOpenFailure(number, 2, "").Write(ref writer)
        );

        await reset;
    }

    /// <summary>It can be in the middle of an upload.</summary>
    [Fact]
    public async Task The_target_of_a_remote_tunnel_sees_a_reset()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = (IPEndPoint)listener.LocalEndpoint;
        await using var scene = await ChannelScene.CreateAsync(
            connect: (_, cancel) =>
                SocketLink.ConnectAsync(new DnsEndPoint("127.0.0.1", address.Port), cancel)
        );
        await using var tunnel = await HostTunnel.OpenAsync(scene);
        await HostTunnel.ConnectAsync(scene, 7);
        using var target = await listener
            .AcceptTcpClientAsync(CancellationToken.None)
            .AsTask()
            .Bounded();
        var number = await HostTunnel.ReadConfirmationAsync(scene, 7);
        await scene.SendDataAsync(number, [1]);
        await target.GetStream().ReadExactlyAsync(new byte[1], CancellationToken.None);
        var reset = TunnelClient.ResetAsync(
            target.GetStream().ReadAsync(new byte[1], CancellationToken.None).AsTask()
        );

        scene.Host.HangUp();

        await reset;
    }
}
