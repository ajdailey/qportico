using System.Threading.Channels;

namespace QPortico.App.Session;

/// <summary>
/// Bytes waiting for the host. Input is never dropped. Answers of the terminal are, beyond
/// <see cref="ReplyBytes"/>, because a program can cause any number of them without reading.
/// </summary>
internal sealed class OutgoingData
{
    /// <summary>The most bytes of answers held.</summary>
    internal const int ReplyBytes = 64 * 1024;

    private readonly Channel<(ReadOnlyMemory<byte> Data, bool Reply)> _waiting =
        Channel.CreateUnbounded<(ReadOnlyMemory<byte>, bool)>(
            new UnboundedChannelOptions { SingleReader = true }
        );

    private int _replies;

    /// <summary>Queues input; does nothing once closed.</summary>
    internal void Send(ReadOnlyMemory<byte> input) => _waiting.Writer.TryWrite((input, false));

    /// <summary>Queues an answer.</summary>
    /// <returns>False when it was dropped.</returns>
    internal bool Reply(ReadOnlyMemory<byte> reply)
    {
        if (Interlocked.Add(ref _replies, reply.Length) > ReplyBytes)
        {
            Interlocked.Add(ref _replies, -reply.Length);
            return false;
        }
        return _waiting.Writer.TryWrite((reply, true));
    }

    /// <summary>Refuses new data; what waits is still sent.</summary>
    internal void Close() => _waiting.Writer.TryComplete();

    /// <summary>Hands the data over in order until it is closed.</summary>
    /// <param name="write">Sends some bytes.</param>
    /// <param name="cancel">Ends the wait.</param>
    internal async Task DrainAsync(
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> write,
        CancellationToken cancel
    )
    {
        await foreach (var (data, reply) in _waiting.Reader.ReadAllAsync(cancel))
        {
            await write(data, cancel);
            if (reply)
            {
                Interlocked.Add(ref _replies, -data.Length);
            }
        }
    }
}
