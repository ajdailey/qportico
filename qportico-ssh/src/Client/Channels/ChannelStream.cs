using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// The waiting reads and writes of a channel's caller. One caller reads and one writes at a time; the two
/// may overlap.
/// </summary>
internal sealed class ChannelStream(Channel channel)
{
    private int _reading;

    /// <summary>Reads what has arrived. A cancel takes nothing.</summary>
    /// <returns>The number of bytes, 0 once the host has ended its output, and whether it is error text.</returns>
    /// <exception cref="IOException">The channel is disposed or the connection has ended.</exception>
    /// <exception cref="InvalidOperationException">Another read waits.</exception>
    internal async ValueTask<(int Count, bool IsError)> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancel
    )
    {
        ArgumentOutOfRangeException.ThrowIfZero(buffer.Length);
        cancel.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _reading, 1) != 0)
        {
            throw new InvalidOperationException("Another read waits.");
        }
        try
        {
            while (true)
            {
                if (channel.TryRead(buffer.Span) is { } part)
                {
                    return part;
                }
                await channel.Readable.WaitAsync(cancel).ConfigureAwait(false);
            }
        }
        finally
        {
            Volatile.Write(ref _reading, 0);
        }
    }

    /// <summary>
    /// Sends data after all earlier data, and returns when it is out. A cancel while an earlier write is on
    /// its way sends nothing of this one; after that the whole of it still goes out.
    /// </summary>
    /// <exception cref="IOException">The channel or the connection has ended.</exception>
    internal ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancel) =>
        SendAsync(data, waitsForEnd: true, cancel);

    /// <summary>
    /// Sends data after all earlier data, and returns while it is still on its way. A failure after that shows in the
    /// next call. <see cref="FlushAsync"/> waits for the end.
    /// </summary>
    /// <exception cref="IOException">The channel or the connection has ended.</exception>
    internal ValueTask WriteAheadAsync(ReadOnlyMemory<byte> data, CancellationToken cancel) =>
        SendAsync(data, waitsForEnd: false, cancel);

    /// <summary>Waits until all data is out.</summary>
    /// <exception cref="IOException">The channel or the connection has ended.</exception>
    internal async Task FlushAsync(CancellationToken cancel)
    {
        if (!await channel.Written.WaitAsync(cancel).ConfigureAwait(false))
        {
            throw channel.EndOfInput()!;
        }
    }

    private async ValueTask SendAsync(
        ReadOnlyMemory<byte> data,
        bool waitsForEnd,
        CancellationToken cancel
    )
    {
        cancel.ThrowIfCancellationRequested();
        // Before the channel's lock, which the receive flow of all channels needs.
        var copy = data.Length > SendSlot.Kept ? new Secret(data.Span) : null;
        try
        {
            while (true)
            {
                var sending = channel.Write(data.Span, ref copy, out var isTaken);
                if (isTaken && !waitsForEnd)
                {
                    return;
                }
                if (await sending.WaitAsync(cancel).ConfigureAwait(false) && isTaken)
                {
                    return;
                }
                // Look again: there is room now, or a reason why there is none.
            }
        }
        finally
        {
            copy?.Dispose();
        }
    }
}
