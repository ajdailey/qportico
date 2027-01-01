using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// Valid messages of the host in any order, for channels in any state. The connection goes on or ends with
/// a broken rule; it never fails in another way, and everything ends with it.
/// </summary>
public sealed class ChannelFuzzTests
{
    private const int _steps = 100;

    /// <summary>A run is a whole connection with <see cref="_steps"/> messages.</summary>
    private static readonly int _runs = Math.Max(1, Mutator.Cases / 650);

    [Fact]
    public async Task Any_order_of_messages_ends_in_order()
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
        await using var scene = await ChannelScene.CreateAsync();
        var (open, _) = await scene.StartAsync();
        var (closed, _) = await scene.StartAsync();
        await closed.DisposeAsync();
        var opening = scene.Connection.StartCommandAsync("run", CancellationToken.None);
        var waits = new List<Task>
        {
            opening,
            open.WaitForExitAsync(CancellationToken.None),
            open.WriteAsync(new byte[2_000_000], CancellationToken.None).AsTask(),
            open.ReadAsync(new byte[1], CancellationToken.None).AsTask(),
        };
        // Until the client has sent its request, a confirmation would be for no channel.
        byte[] message;
        do
        {
            message = await scene.Host.ReadAnyAsync();
        } while (message[0] != MessageType.ChannelOpen);

        try
        {
            for (var step = 0; step < _steps; step++)
            {
                await SendOneAsync(scene, random);
            }
        }
        catch (IOException)
        {
            // The client has closed the connection.
        }
        await scene.Connection.DisposeAsync().AsTask().Bounded();

        foreach (var wait in waits)
        {
            try
            {
                await wait.Bounded();
            }
            catch (IOException e)
            {
                var isKnown =
                    e is not SshException { InnerException: { } cause }
                    || cause is IOException or ProtocolException or ObjectDisposedException;
                Assert.True(isKnown, e.ToString());
            }
        }
    }

    private static Task SendOneAsync(ChannelScene scene, SeededRandom random)
    {
        // One in fifty is for a channel that does not exist.
        var number = random.Next(50) == 0 ? 9u : (uint)random.Next(3);
        return random.Next(12) switch
        {
            0 or 1 or 2 => scene.SendDataAsync(number, new byte[random.Next(30_000)]),
            3 => scene.SendDataAsync(number, new byte[random.Next(30_000)], (uint)random.Next(3)),
            4 or 5 => scene.GrantAsync(number, (uint)random.Next(100_000)),
            6 => scene.RequestAsync(number, "exit-status", [0, 0, 0, 1], random.Next(2) == 0),
            7 => scene.RequestAsync(number, "mock", [], wantReply: true),
            8 => scene.SendAsync(MessageType.ChannelEof, number),
            9 => random.Next(4) == 0
                ? scene.SendAsync(MessageType.ChannelClose, number)
                : Task.CompletedTask,
            10 => random.Next(6) == 0
                ? scene.SendAsync(MessageType.ChannelSuccess, number)
                : Task.CompletedTask,
            _ => random.Next(3) == 0 ? scene.ConfirmAsync(2) : Task.CompletedTask,
        };
    }
}
