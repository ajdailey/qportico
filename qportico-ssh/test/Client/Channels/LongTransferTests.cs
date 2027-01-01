using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// Transfers longer than all windows and buffers on the way. They need a host that counts its windows right, which
/// the server library of <see cref="ManagedHost"/> does not.
/// </summary>
public sealed class LongTransferTests
{
    /// <summary>The host connects to nothing, so any address does.</summary>
    private static readonly DnsEndPoint _target = new("127.0.0.1", 5);

    private static readonly byte[] _data = RandomNumberGenerator.GetBytes(8_000_000);
    private static readonly byte[] _answer =
    [
        .. _data,
        .. Encoding.ASCII.GetBytes(EchoServer.Goodbye),
    ];

    public static TheoryData<string> Kinds => ["local", "proxy", "proxy4", "proxy4a"];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_tunnel_carries_all_of_both_directions(string kind)
    {
        await using var scene = await ChannelScene.CreateAsync();
        var host = new HostEcho(scene).RunAsync();
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, kind, _target);
        using var client = await TunnelClient.DialAsync(tunnel, kind, _target).Beside(host);
        var stream = client.GetStream();
        using var received = new MemoryStream();

        await Extensions
            .Together(
                "Transfer",
                ("writer", WriteAsync()),
                ("reader", stream.CopyToAsync(received, CancellationToken.None))
            )
            .Beside(host);

        Assert.Equal(_answer, received.ToArray());

        async Task WriteAsync()
        {
            await stream.WriteAsync(_data, CancellationToken.None);
            client.Client.Shutdown(SocketShutdown.Send);
        }
    }

    [Fact]
    public async Task A_remote_tunnel_carries_all_of_both_directions()
    {
        await using var echo = new EchoServer();
        await using var scene = await ChannelScene.CreateAsync(
            connect: (_, cancel) => SocketLink.ConnectAsync(echo.Address, cancel)
        );
        await using var tunnel = await HostTunnel.OpenAsync(scene);
        var host = new HostEcho(scene);
        var running = host.RunAsync();

        Assert.Equal(_answer, await host.SendAsync(10, _data).Beside(running));
    }

    [Fact]
    public async Task A_program_gets_all_input_and_gives_all_output()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var host = new HostEcho(scene).RunAsync();
        await using var command = await scene
            .Connection.StartCommandAsync("cat", CancellationToken.None)
            .Beside(host);

        var reading = command.ReadToEndAsync();
        await Extensions
            .Together("Transfer", ("writer", WriteAsync()), ("reader", reading))
            .Beside(host);

        Assert.Equal(_answer, (await reading).Output);

        async Task WriteAsync()
        {
            await command.WriteAsync(_data, CancellationToken.None);
            command.CloseInput();
        }
    }

    /// <summary>Its data fills every buffer on the way.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_client_that_does_not_read_holds_up_no_other(string kind)
    {
        await using var scene = await ChannelScene.CreateAsync();
        var host = new HostEcho(scene).RunAsync();
        await using var tunnel = await TunnelClient.OpenAsync(scene.Connection, kind, _target);
        using var stuck = await TunnelClient.DialAsync(tunnel, kind, _target).Beside(host);
        var writing = FillAsync(stuck.GetStream());

        using var client = await TunnelClient.DialAsync(tunnel, kind, _target).Beside(host);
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
}
