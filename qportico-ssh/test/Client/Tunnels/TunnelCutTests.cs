using System.Net.Sockets;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>A small tunnel cuts connections while they end, reset and carry data, and while it ends itself.</summary>
public sealed class TunnelCutTests
{
    private const int _programs = 8;

    public static TheoryData<int> Seeds => [.. Enumerable.Range(0, 10)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Cuts_that_cross_ends_leave_nothing(int seed)
    {
        await using var echo = new EchoServer();
        var log = new TestLog();
        var time = new ManualTime();
        await using var workers = new TestWorkers(log);
        using var closed = new CancellationTokenSource();
        var tunnels = new TunnelSet(
            new SshTunnelLimits { Connections = 3 },
            log,
            workers.Workers,
            time,
            closed.Token
        );
        await using var tunnel = (Tunnel)
            await tunnels.OpenLocalAsync(
                TunnelClient.AnyPort,
                echo.Address,
                (_, _, _, cancel) => SocketLink.ConnectAsync(echo.Address, cancel),
                CancellationToken.None
            );

        await Task.WhenAll(
                Enumerable
                    .Range(0, _programs)
                    .Select(part => Task.Run(() => UseAsync(part), CancellationToken.None))
            )
            .Bounded();
        if (seed % 2 == 0)
        {
            await Wait.Until(() => tunnel.Open == 0);
        }
        await closed.CancelAsync();
        await tunnel.DisposeAsync().AsTask().Bounded();

        Assert.Empty(tunnel.Places);
        await Wait.Until(() => echo.Connections.All(each => each.IsCompleted));
        Assert.DoesNotContain(log.Lines, line => line.Contains("Background task"));

        async Task UseAsync(int part)
        {
            var random = new SeededRandom(seed * 100 + part);
            for (var i = 0; i < 40; i++)
            {
                // Every connection that is half closed or writes at this moment can give way.
                time.Advance(Tunnel.LeastSilence);
                try
                {
                    await UseOnceAsync(random);
                }
                catch (Exception e) when (e is IOException or SocketException)
                {
                    // Refused or cut.
                }
            }
        }

        async Task UseOnceAsync(SeededRandom random)
        {
            using var client = await TunnelClient.ReachAsync(tunnel);
            var stream = client.GetStream();
            var kind = random.Next(4);
            if (kind != 0)
            {
                await stream.WriteAsync(new byte[random.Next(1, 60_000)], CancellationToken.None);
            }
            if (kind == 1)
            {
                client.Client.LingerState = new LingerOption(true, 0);
            }
            else if (kind == 2)
            {
                client.Client.Shutdown(SocketShutdown.Send);
                await stream.CopyToAsync(Stream.Null, CancellationToken.None);
            }
        }
    }
}
