using System.Threading.Channels;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// One end of a connection in memory. Like the output of a program, a read that waits does not end
/// with a cancel, only with the stream. Two reads or two writes at once are an error of the caller.
/// </summary>
internal sealed class DuplexStream : Stream
{
    private readonly Channel<byte[]> _incoming;
    private readonly Channel<byte[]> _outgoing;
    private byte[] _rest = [];
    private int _reading;
    private int _writing;
    private int _writes;

    private DuplexStream(Channel<byte[]> incoming, Channel<byte[]> outgoing)
    {
        _incoming = incoming;
        _outgoing = outgoing;
    }

    /// <summary>The most bytes one read returns.</summary>
    internal int Chunk { get; init; } = int.MaxValue;

    /// <summary>The writes that have begun, the one that waits for room included.</summary>
    internal int Writes => Volatile.Read(ref _writes);

    /// <summary>Called when this end is closed.</summary>
    internal Action? Closing { get; set; }

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Makes both ends.</summary>
    /// <param name="chunk">The most bytes a read of the near end returns.</param>
    /// <param name="room">
    /// The writes each direction holds before the next one waits for a read, as a full socket does.
    /// </param>
    internal static (DuplexStream Near, DuplexStream Far) Create(
        int chunk = int.MaxValue,
        int room = int.MaxValue
    )
    {
        var one = Create();
        var other = Create();
        return (new DuplexStream(one, other) { Chunk = chunk }, new DuplexStream(other, one));

        Channel<byte[]> Create() =>
            room == int.MaxValue
                ? Channel.CreateUnbounded<byte[]>()
                : Channel.CreateBounded<byte[]>(room);
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        Assert.Equal(0, Interlocked.Exchange(ref _reading, 1));
        try
        {
            if (_rest.Length == 0)
            {
                if (!await _incoming.Reader.WaitToReadAsync(CancellationToken.None))
                {
                    return 0;
                }
                _rest = await _incoming.Reader.ReadAsync(CancellationToken.None);
            }
            var count = Math.Min(Math.Min(buffer.Length, Chunk), _rest.Length);
            _rest.AsSpan(0, count).CopyTo(buffer.Span);
            _rest = _rest[count..];
            return count;
        }
        finally
        {
            Volatile.Write(ref _reading, 0);
        }
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Assert.Equal(0, Interlocked.Exchange(ref _writing, 1));
        Interlocked.Increment(ref _writes);
        try
        {
            await _outgoing.Writer.WriteAsync(buffer.ToArray(), cancellationToken);
        }
        catch (ChannelClosedException e)
        {
            throw new IOException("The other end is closed.", e);
        }
        finally
        {
            Volatile.Write(ref _writing, 0);
        }
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    /// <summary>
    /// Goes into the same queue as <see cref="WriteAsync"/> and never waits. On Windows <c>SslStream</c> sends an
    /// alert this way.
    /// </summary>
    public override void Write(byte[] buffer, int offset, int count)
    {
        Assert.Equal(0, Interlocked.Exchange(ref _writing, 1));
        try
        {
            if (!_outgoing.Writer.TryWrite(buffer[offset..(offset + count)]))
            {
                throw new IOException("The other end is closed, or has no room.");
            }
        }
        finally
        {
            Volatile.Write(ref _writing, 0);
        }
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>Closes both directions, for both ends.</summary>
    protected override void Dispose(bool disposing)
    {
        Closing?.Invoke();
        _incoming.Writer.TryComplete();
        _outgoing.Writer.TryComplete();
        base.Dispose(disposing);
    }
}
