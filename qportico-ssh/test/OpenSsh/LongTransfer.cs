using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.OpenSsh;

/// <summary>Sends random data to a program that echoes it, in both directions at once.</summary>
internal static class LongTransfer
{
    private const int _part = 1_000_000;

    /// <summary>What goes each way: 20, or what a longer run asks for.</summary>
    internal static readonly int Megabytes = TestSettings.Number(
        "QPORTICO_TRANSFER_MB",
        20,
        1,
        1_000
    );

    private static readonly int _many = _part * Megabytes;

    /// <summary>
    /// Returns once all of it has come back unchanged and the program has ended. Each step has its own bound. The
    /// whole transfer has none, as it takes long on a busy host.
    /// </summary>
    internal static async Task RunAsync(ISshCommand command)
    {
        var input = RandomNumberGenerator.GetBytes(_many);
        await BothAsync(
            WriteAsync(command, input),
            CompareAsync(
                async buffer => (await command.ReadAsync(buffer, CancellationToken.None)).Count,
                input
            )
        );
    }

    /// <summary>The same through a tunnel to an <see cref="EchoServer"/>.</summary>
    internal static async Task RunAsync(TcpClient client)
    {
        var input = RandomNumberGenerator.GetBytes(_many);
        var stream = client.GetStream();
        await BothAsync(
            SendAsync(),
            CompareAsync(
                buffer => stream.ReadAsync(buffer, CancellationToken.None).AsTask(),
                [.. input, .. Encoding.ASCII.GetBytes(EchoServer.Goodbye)]
            )
        );

        async Task SendAsync()
        {
            for (var at = 0; at < input.Length; at += _part)
            {
                await stream
                    .WriteAsync(input.AsMemory(at, _part), CancellationToken.None)
                    .AsTask()
                    .Bounded();
            }
            client.Client.Shutdown(SocketShutdown.Send);
        }
    }

    /// <summary>Only sends the data, to a program that reads all of it and prints nothing.</summary>
    internal static async Task SendAsync(ISshCommand command)
    {
        await WriteAsync(command, new byte[_many]);
        var (count, _) = await command
            .ReadAsync(new byte[1], CancellationToken.None)
            .AsTask()
            .Bounded();
        Assert.Equal(0, count);
    }

    /// <summary>The first failure shows, also while the other direction still waits.</summary>
    private static async Task BothAsync(Task writing, Task reading)
    {
        await await Task.WhenAny(writing, reading);
        await Task.WhenAll(writing, reading);
    }

    private static async Task WriteAsync(ISshCommand command, byte[] input)
    {
        for (var at = 0; at < input.Length; at += _part)
        {
            var part = input.AsMemory(at, _part);
            await command.WriteAsync(part, CancellationToken.None).AsTask().Bounded();
        }
        command.CloseInput();
    }

    private static async Task CompareAsync(Func<byte[], Task<int>> read, byte[] input)
    {
        var buffer = new byte[100_000];
        var at = 0;
        while (true)
        {
            var count = await read(buffer).Bounded();
            if (count == 0)
            {
                Assert.Equal(input.Length, at);
                return;
            }
            Assert.InRange(count, 0, input.Length - at);
            var isSame = input.AsSpan(at, count).SequenceEqual(buffer.AsSpan(0, count));
            Assert.True(isSame, $"The output differs after {at} bytes.");
            at += count;
        }
    }
}
