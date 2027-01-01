using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// Turns the host's bytes into packets. Used by one flow at a time. The stream belongs to the caller.
/// </summary>
/// <param name="stream">The connection, after the version lines.</param>
/// <param name="mostPackets">The packets one key may protect; tests lower it.</param>
internal sealed class PacketReader(Stream stream, uint mostPackets = uint.MaxValue) : IDisposable
{
    /// <summary>The packets a host can send before the login ends.</summary>
    internal const int MostLoginPackets = 10_000;

    /// <summary>Their bytes.</summary>
    internal const int MostLoginBytes = 4 * 1024 * 1024;

    private readonly CipherSlot _slot = new(mostPackets);

    /// <summary>Holds what the host sent, decrypted: it can be what a program printed.</summary>
    private readonly Secret _buffer = new(PacketCipher.BufferSize);

    /// <summary>Where the next packet starts in the buffer.</summary>
    private int _start;

    /// <summary>The end of what has arrived.</summary>
    private int _end;

    /// <summary>A read that <see cref="WatchAsync"/> left waiting.</summary>
    private Task<int>? _pending;

    private long _received;
    private int _loginPackets;
    private int _loginBytes;

    /// <summary>Set it once the login has succeeded: it lifts the bounds on what comes before.</summary>
    internal bool LoggedIn { get; set; }

    /// <summary>The packets of the host, under all keys. Readable from any thread.</summary>
    internal long Received => Volatile.Read(ref _received);

    /// <summary>The sequence number of the packet read last.</summary>
    internal uint LastSequence => unchecked(_slot.Sequence - 1);

    /// <summary>What the host's key has protected.</summary>
    internal Traffic Traffic => _slot.Traffic;

    /// <summary>Reads the next packet. An exception ends the reader, a cancel included.</summary>
    /// <returns>Its payload, one byte or more; valid until the next call.</returns>
    /// <exception cref="ProtocolException">The packet breaks a rule or was changed.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async ValueTask<ReadOnlyMemory<byte>> ReadAsync(CancellationToken cancel)
    {
        try
        {
            var cipher = _slot.Current;
            while (true)
            {
                var needed = cipher.Needed;
                while (_end - _start < needed)
                {
                    await FillAsync(cancel).ConfigureAwait(false);
                }
                var packet = _buffer.Array.AsMemory(_start, needed);
                if (cipher.Open(_slot.Sequence, packet.Span, out var payload))
                {
                    _start += needed;
                    _slot.Count(needed);
                    Volatile.Write(ref _received, _received + 1);
                    CountLogin(needed);
                    return packet[payload];
                }
            }
        }
        catch
        {
            _slot.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Notices that the host hangs up while the user answers a question. It takes at most one buffer
    /// of what the host sends, and leaves it unopened for <see cref="ReadAsync"/>.
    /// </summary>
    /// <remarks>
    /// A cancel ends only the wait and not the read, which the next call takes over: the output of a
    /// program cannot be read with a cancel on every system.
    /// </remarks>
    /// <param name="cancel">Ends the watch; the reader stays usable.</param>
    /// <returns>A task that ends only with an exception.</returns>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task WatchAsync(CancellationToken cancel)
    {
        MakeRoom();
        while (_end < _buffer.Length)
        {
            _pending ??= stream
                .ReadAsync(_buffer.Array.AsMemory(_end), CancellationToken.None)
                .AsTask();
            await FillAsync(cancel).ConfigureAwait(false);
        }
        await Task.Delay(Timeout.Infinite, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Asks the user and watches the connection meanwhile: a host that hangs up ends the question, and
    /// one that goes on sending fills no memory.
    /// </summary>
    /// <param name="ask">Must end when its token is canceled.</param>
    /// <param name="cancel">Ends the question; the reader stays usable.</param>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task<T> AskAsync<T>(
        Func<CancellationToken, ValueTask<T>> ask,
        CancellationToken cancel
    )
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var watching = WatchAsync(stop.Token);
        var asking = StartAsync();
        await Task.WhenAny(asking, watching).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);
        await watching.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            // An answer that came with the end is the caller's to clear.
            return await asking.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (watching.IsFaulted)
        {
            await watching.ConfigureAwait(false);
            throw;
        }

        // An exception before its first wait becomes the task's, too.
        async Task<T> StartAsync() => await ask(stop.Token).ConfigureAwait(false);
    }

    /// <summary>Uses new keys from the next packet on; call it for the host's <c>NEWKEYS</c>.</summary>
    /// <param name="cipher">Belongs to the reader from now on.</param>
    /// <param name="resetSequence">Whether the key exchange is strict.</param>
    internal void SwitchTo(PacketCipher cipher, bool resetSequence) =>
        _slot.SwitchTo(cipher, resetSequence);

    /// <summary>
    /// Ends the reader and clears what the host sent. A read still waiting ends when the caller closes
    /// the stream.
    /// </summary>
    public void Dispose()
    {
        _slot.Dispose();
        _buffer.Dispose();
        if (_pending is { } pending)
        {
            _ = ObserveAsync(pending);
        }
    }

    /// <summary>Takes what has arrived: one byte or more, and at most what fits.</summary>
    private async ValueTask FillAsync(CancellationToken cancel)
    {
        int count;
        if (_pending is { } pending)
        {
            count = await pending.WaitAsync(cancel).ConfigureAwait(false);
            _pending = null;
        }
        else
        {
            MakeRoom();
            count = await stream
                .ReadAsync(_buffer.Array.AsMemory(_end), cancel)
                .ConfigureAwait(false);
        }
        if (count == 0)
        {
            throw new EndOfStreamException("The host closed the connection.");
        }
        _end += count;
    }

    /// <summary>Moves what is left to the front. Not while a read waits, which has its place.</summary>
    private void MakeRoom()
    {
        if (_start == 0 || _pending is not null)
        {
            return;
        }
        _buffer.Span[_start.._end].CopyTo(_buffer.Span);
        _end -= _start;
        _start = 0;
    }

    private void CountLogin(int bytes)
    {
        if (LoggedIn)
        {
            return;
        }
        _loginPackets++;
        _loginBytes += bytes;
        if (_loginPackets > MostLoginPackets || _loginBytes > MostLoginBytes)
        {
            throw new ProtocolException("The host sent too much before the login.");
        }
    }

    /// <summary>Takes the failure of a read nobody waits for, so it is not reported as unhandled.</summary>
    private static async Task ObserveAsync(Task pending) =>
        await pending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
}
