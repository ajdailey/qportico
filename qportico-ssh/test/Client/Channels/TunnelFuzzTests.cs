using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// A host that opens, uses and closes tunneled connections in any order, and agrees to what it likes. Nothing of
/// it stays behind.
/// </summary>
public sealed class TunnelFuzzTests
{
    private const int _steps = 100;

    /// <summary>A run is a whole connection with <see cref="_steps"/> messages.</summary>
    private static readonly int _runs = Math.Max(1, Mutator.Cases / 1_000);

    [Fact]
    public async Task Any_order_of_messages_leaves_nothing_behind()
    {
        for (var run = 0; run < _runs; run++)
        {
            var seed = unchecked(Mutator.Seed + run);
            try
            {
                await RunAsync(new SeededRandom(seed));
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"Seed {seed}: {e.Message}", e);
            }
        }
    }

    private static async Task RunAsync(SeededRandom random)
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        var tunnel = await HostTunnel.OpenAsync(scene);
        var second = HostTunnel.AskAsync(scene, 0);
        await HostTunnel.ReadListenAsync(scene, "tcpip-forward", 0, wantReply: true);
        var closing = Task.CompletedTask;
        try
        {
            for (var step = 0; step < _steps; step++)
            {
                await SendOneAsync(scene, random);
                if (random.Next(5) == 0 && target.Links.LastOrDefault() is { } link)
                {
                    UseLink(link, random);
                }
                if (random.Next(200) == 0)
                {
                    closing = tunnel.DisposeAsync().AsTask();
                }
            }
        }
        catch (IOException)
        {
            // The client has closed the connection.
        }

        await scene.Connection.DisposeAsync().AsTask().Bounded();

        await closing.Bounded();
        await tunnel.Stopped.WaitAsync();
        foreach (var link in target.Links)
        {
            Assert.True(link.Disposed.IsCompleted);
        }
        try
        {
            await using var opened = await second.Bounded();
        }
        catch (SshException)
        {
            // Refused, or the connection ended before the answer.
        }
    }

    private static void UseLink(FakeLink link, SeededRandom random)
    {
        switch (random.Next(4))
        {
            case 0:
                link.End();
                break;
            case 1:
                link.End(new IOException("mock"));
                break;
            case 2:
                link.RefuseData();
                break;
            default:
                link.TrySend(new byte[random.Next(1, 30_000)]);
                break;
        }
    }

    private static Task SendOneAsync(ChannelScene scene, SeededRandom random)
    {
        var number = (uint)random.Next(6);
        return random.Next(40) switch
        {
            < 10 => HostTunnel.ConnectAsync(
                scene,
                (uint)random.Next(3),
                port: random.Next(4) == 0 ? 1 : 4_000
            ),
            < 20 => scene.SendDataAsync(number, new byte[random.Next(30_000)]),
            < 26 => scene.GrantAsync(number, (uint)random.Next(100_000)),
            < 30 => scene.SendAsync(MessageType.ChannelEof, number),
            < 34 => scene.SendAsync(MessageType.ChannelClose, number),
            < 36 => scene.RequestAsync(number, "mock", [], wantReply: true),
            36 => scene.SendAsync(MessageType.ChannelSuccess, number),
            37 => scene.Host.SendAsync([MessageType.RequestFailure]),
            38 => HostTunnel.AgreeAsync(scene, (uint)random.Next(3)),
            _ => scene.ConfirmAsync(number),
        };
    }
}
