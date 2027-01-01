using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// One write of the caller, on its way in packets as far as the host's window allows. The next one waits
/// until it is out, so a caller that cancels again and again queues nothing. The channel guards it.
/// </summary>
#pragma warning disable CA1001 // Abort clears the buffer.
internal sealed class SendSlot
#pragma warning restore CA1001
{
    /// <summary>
    /// The longest buffer it keeps for the next write. Each longer write costs a pinned array of its own, and many of
    /// them make the garbage collector run over the whole heap.
    /// </summary>
    internal const int Kept = 64 * 1024;

    private const int _least = 1_024;

    /// <summary>What a user types can be a password, so it is cleared once it is sent.</summary>
    private Secret? _buffer;

    private TaskCompletionSource<bool>? _done;
    private int _length;
    private int _taken;
    private int _sent;

    /// <summary>What the host still takes.</summary>
    private uint _window;

    private int _mostInPacket;

    /// <summary>
    /// Ends when the write is sent: true for all of it, false when the channel has ended. Null when there
    /// is room.
    /// </summary>
    internal Task<bool>? Sending => _done?.Task;

    /// <summary>Whether a packet can go out.</summary>
    internal bool HasPacket => _length > _taken && _window > 0;

    /// <summary>The host has opened the channel.</summary>
    /// <param name="window">The data it takes at first.</param>
    /// <param name="mostInPacket">The most data in one packet.</param>
    internal void Open(uint window, int mostInPacket) =>
        (_window, _mostInPacket) = (window, mostInPacket);

    /// <summary>The host takes more data.</summary>
    /// <exception cref="ProtocolException">The window would pass 2^32 - 1 bytes (RFC 4254 Sec 5.2).</exception>
    internal void Grant(uint bytes)
    {
        if (bytes > uint.MaxValue - _window)
        {
            throw new ProtocolException("The host grants a window of more than 2^32 - 1 bytes.");
        }
        _window += bytes;
    }

    /// <summary>Copies a write of at most <see cref="Kept"/> bytes.</summary>
    internal Task<bool> Fill(ReadOnlySpan<byte> data)
    {
        if (_buffer is null || _buffer.Length < data.Length)
        {
            _buffer?.Dispose();
            _buffer = new Secret(Math.Max(data.Length, _least));
        }
        data.CopyTo(_buffer.Span);
        return Start(data.Length);
    }

    /// <summary>Takes over a copy of a longer write.</summary>
    internal Task<bool> Fill(Secret data)
    {
        _buffer?.Dispose();
        _buffer = data;
        return Start(data.Length);
    }

    /// <summary>
    /// Takes the next bytes for a packet. There must be <see cref="HasPacket"/>, and <see cref="Sent"/> must
    /// follow.
    /// </summary>
    internal (int Start, int Count) Take()
    {
        var start = _taken;
        var count = (int)Math.Min(Math.Min(_length - start, _mostInPacket), _window);
        _taken += count;
        _window -= (uint)count;
        return (start, count);
    }

    /// <summary>
    /// The bytes of a packet that was taken. Needs no lock: nothing changes them before <see cref="Sent"/>.
    /// </summary>
    internal ReadOnlySpan<byte> Part(int start, int count) => _buffer!.Span.Slice(start, count);

    /// <summary>The packet taken last has ended.</summary>
    /// <param name="isOut">
    /// Whether it is out. When it failed the connection ends, and <see cref="Abort"/> ends the write.
    /// </param>
    internal void Sent(bool isOut)
    {
        _sent = _taken;
        if (_done is null)
        {
            // Given up meanwhile.
            Drop();
        }
        else if (isOut && _sent == _length)
        {
            Finish(true);
            if (_buffer!.Length > Kept)
            {
                Drop();
            }
            else
            {
                Secret.Clear(_buffer.Span[.._length]);
                (_length, _taken, _sent) = (0, 0, 0);
            }
        }
    }

    /// <summary>
    /// The host takes no more. Gives the write up, unless its last byte is in the packet under way: the host can
    /// close the channel because of that packet, before we know that it is out.
    /// </summary>
    internal void AbortRest()
    {
        if (_sent == _taken || _taken < _length)
        {
            Abort();
        }
    }

    /// <summary>Gives the write up. A packet that is under way keeps its bytes until it is out.</summary>
    internal void Abort()
    {
        Finish(false);
        if (_sent == _taken)
        {
            Drop();
        }
        else
        {
            _length = _taken;
        }
    }

    private Task<bool> Start(int length)
    {
        (_length, _taken, _sent) = (length, 0, 0);
        _done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return _done.Task;
    }

    private void Finish(bool whole)
    {
        _done?.TrySetResult(whole);
        _done = null;
    }

    private void Drop()
    {
        _buffer?.Dispose();
        _buffer = null;
        (_length, _taken, _sent) = (0, 0, 0);
    }
}
