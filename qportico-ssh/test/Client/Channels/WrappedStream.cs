namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>A stream around another one. A test overrides what it needs.</summary>
internal abstract class WrappedStream(Stream inner) : Stream
{
    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => inner.ReadAsync(buffer, cancellationToken);

    public override ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => inner.WriteAsync(buffer, cancellationToken);

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Once told, a read or write that fails lingers until it is released, as a system can hold on to a buffer
/// after the socket was closed.
/// </summary>
internal sealed class LingeringStream(Stream inner) : WrappedStream(inner)
{
    private readonly TaskCompletionSource _released = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private readonly TaskCompletionSource _reads = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private volatile TaskCompletionSource? _writeWaits;

    private readonly TaskCompletionSource _writes = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>Ends once a write from now on waits for the host to read.</summary>
    internal Task NextWaitingWrite()
    {
        _writeWaits = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _writeWaits.Task;
    }

    /// <summary>Which operation lingers.</summary>
    internal (bool Reads, bool Writes) Lingers { get; set; }

    /// <summary>Ends once each of them does.</summary>
    internal Task AllLinger =>
        Task.WhenAll(
            Lingers.Reads ? _reads.Task : Task.CompletedTask,
            Lingers.Writes ? _writes.Task : Task.CompletedTask
        );

    /// <summary>Whether the packet of a write was cleared while the write still had it.</summary>
    internal bool WasCleared { get; private set; }

    internal void Release() => _released.TrySetResult();

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        var count = await base.ReadAsync(buffer, cancellationToken);
        if (count == 0 && Lingers.Reads)
        {
            _reads.TrySetResult();
            await _released.Task;
        }
        return count;
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var writing = base.WriteAsync(buffer, cancellationToken);
            if (!writing.IsCompleted)
            {
                _writeWaits?.TrySetResult();
            }
            await writing;
        }
        catch (IOException) when (Lingers.Writes)
        {
            _writes.TrySetResult();
            await _released.Task;
            WasCleared = !buffer.Span.ContainsAnyExcept((byte)0);
            throw;
        }
    }
}

/// <summary>
/// Once told, holds the end of the next write: the host has the packet and the client does not know it yet.
/// </summary>
internal sealed class HeldStream(Stream inner) : WrappedStream(inner)
{
    private readonly TaskCompletionSource _isOut = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private readonly TaskCompletionSource _released = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private int _holds;

    /// <summary>Holds the next write.</summary>
    /// <returns>Ends once the packet is out.</returns>
    internal Task HoldNext()
    {
        Volatile.Write(ref _holds, 1);
        return _isOut.Task;
    }

    /// <summary>Ends the write.</summary>
    /// <param name="failure">What the system reports; null when it took the packet.</param>
    internal void Release(IOException? failure = null)
    {
        if (failure is null)
        {
            _released.TrySetResult();
        }
        else
        {
            _released.TrySetException(failure);
        }
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        await base.WriteAsync(buffer, cancellationToken);
        if (Interlocked.Exchange(ref _holds, 0) == 1)
        {
            _isOut.TrySetResult();
            await _released.Task;
        }
    }
}

/// <summary>
/// Once told, takes every write and gives back bytes from memory. Neither waits nor allocates, so a flow
/// runs through on the thread that starts it.
/// </summary>
internal sealed class MemoryLane(Stream inner) : WrappedStream(inner)
{
    private ReadOnlyMemory<byte>? _incoming;

    /// <summary>The writes it has taken.</summary>
    internal int Writes { get; private set; }

    internal void Detach(ReadOnlyMemory<byte> incoming) => _incoming = incoming;

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        if (_incoming is not { } incoming)
        {
            return base.ReadAsync(buffer, cancellationToken);
        }
        var count = Math.Min(buffer.Length, incoming.Length);
        incoming.Span[..count].CopyTo(buffer.Span);
        _incoming = incoming[count..];
        return ValueTask.FromResult(count);
    }

    public override ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        if (_incoming is null)
        {
            return base.WriteAsync(buffer, cancellationToken);
        }
        Writes++;
        return ValueTask.CompletedTask;
    }
}
