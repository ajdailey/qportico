using System.Collections.Concurrent;
using System.Net.Sockets;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>Connections that open and carry data while their tunnel, the host or the program ends.</summary>
public sealed class TunnelRaceTests
{
    public static TheoryData<int> Seeds => [.. Enumerable.Range(0, 10)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Ends_that_cross_opens_and_data_leave_nothing(int seed)
    {
        await using var target = new FakeTarget();
        await using var scene = await target.CreateAsync();
        var remote = await HostTunnel.OpenAsync(scene);
        var local = await scene.Connection.OpenLocalTunnelAsync(
            TunnelClient.AnyPort,
            FakeTarget.Address,
            CancellationToken.None
        );
#pragma warning disable CA5394 // The seed repeats a failure.
        var random = new Random(seed);
        var spins = random.Next(80_000);
#pragma warning restore CA5394
        var clients = new ConcurrentQueue<TcpClient>();

        await Extensions.Together(
            "Race",
            ("host", Task.Run(ConnectByHostAsync, CancellationToken.None)),
            ("client", Task.Run(ConnectHereAsync, CancellationToken.None)),
            ("end", Task.Run(EndAsync, CancellationToken.None))
        );

        scene.Host.HangUp();
        await scene.Connection.DisposeAsync().AsTask().Bounded();
        Assert.True(
            remote.Stopped.IsCancellationRequested && local.Stopped.IsCancellationRequested
        );
        await remote.DisposeAsync().AsTask().Bounded();
        await local.DisposeAsync().AsTask().Bounded();
        Assert.Empty(await scene.Workers.CloseAsync(TestSettings.Bound));
        Assert.All(target.Links, link => Assert.True(link.Disposed.IsCompleted));
        Assert.DoesNotContain(scene.Log.Lines, line => line.Contains("Background task"));
        foreach (var client in clients)
        {
            client.Dispose();
        }

        async Task ConnectByHostAsync()
        {
            try
            {
                for (var i = 0u; i < 6; i++)
                {
                    await HostTunnel.ConnectAsync(scene, 10 + i);
                }
            }
            catch (IOException)
            {
                // Ended.
            }
        }

        async Task ConnectHereAsync()
        {
            try
            {
                for (var i = 0; i < 4; i++)
                {
                    var client = await TunnelClient.ReachAsync(local);
                    clients.Enqueue(client);
                    await client.GetStream().WriteAsync(new byte[100], CancellationToken.None);
                }
            }
            catch (Exception e) when (e is IOException or SocketException)
            {
                // Ended.
            }
        }

        async Task EndAsync()
        {
            Thread.SpinWait(spins);
            switch (seed % 3)
            {
                case 0:
                    await remote.DisposeAsync();
                    await local.DisposeAsync();
                    break;
                case 1:
                    scene.Host.HangUp();
                    break;
                default:
                    await scene.Connection.DisposeAsync();
                    break;
            }
        }
    }
}
