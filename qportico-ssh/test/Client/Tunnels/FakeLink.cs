using System.Threading.Channels;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>One side of a tunnel that the test plays: it sends, ends, fails and takes data when the test says so.</summary>
internal sealed class FakeLink : Link
{
    private readonly Pipe _pipe;

    internal FakeLink()
#pragma warning disable CA2000 // The link disposes it.
        : this(new Pipe()) { }
#pragma warning restore CA2000

    private FakeLink(Pipe pipe)
        : base(pipe) => _pipe = pipe;

    /// <summary>What it was given.</summary>
    internal byte[] Taken => _pipe.Taken();

    /// <summary>The writes that gave it data.</summary>
    internal int Writes => _pipe.Writes;

    /// <summary>Ends when the tunnel has told it that no more data comes.</summary>
    internal Task WritingEnded => _writingEnded.Task;

    internal bool WasAborted { get; private set; }

    internal Task Disposed => _pipe.Disposed;

    private readonly TaskCompletionSource _writingEnded = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    internal void Send(byte[] data) => Assert.True(TrySend(data));

    /// <returns>False after its end.</returns>
    internal bool TrySend(byte[] data) => _pipe.Coming.Writer.TryWrite(data);

    /// <summary>Its data ends, in order or with a failure.</summary>
    internal void End(Exception? failure = null) => _pipe.Coming.Writer.TryComplete(failure);

    /// <summary>It takes no more data.</summary>
    internal void RefuseData(Exception? failure = null) =>
        _pipe.Refusal = failure ?? new IOException("mock");

    /// <summary>A write waits until it is released or disposed.</summary>
    internal void HoldData() =>
        _pipe.Held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void ReleaseData() => _pipe.Held!.TrySetResult();

    /// <summary>The data it was given is not out until it says so.</summary>
    /// <returns>Ends when the tunnel waits for that.</returns>
    internal Task HoldFlush()
    {
        _pipe.Flushed = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        return _pipe.Flushing.Task;
    }

    internal void ReleaseFlush() => _pipe.Flushed!.TrySetResult();

    /// <summary>Ends when all it has sent was read.</summary>
    internal Task AllReadAsync() => Wait.Until(() => _pipe.Coming.Reader.Count == 0);

    internal override void EndWriting()
    {
        _writingEnded.TrySetResult();
        if (_pipe.Refusal is { } refusal)
        {
            throw refusal;
        }
    }

    internal override void Abort()
    {
        WasAborted = true;
        Dispose();
    }

    private sealed class Pipe : PipeStream
    {
        private readonly Lock _lock = new();
        private readonly List<byte> _taken = [];
        private readonly TaskCompletionSource _disposed = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        internal Channel<byte[]> Coming { get; } = Channel.CreateUnbounded<byte[]>();

        internal volatile int Writes;
        internal volatile Exception? Refusal;
        internal volatile TaskCompletionSource? Held;
        internal volatile TaskCompletionSource? Flushed;

        internal TaskCompletionSource Flushing { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task Disposed => _disposed.Task;

        internal byte[] Taken()
        {
            lock (_lock)
            {
                return [.. _taken];
            }
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            try
            {
                var data = await Coming.Reader.ReadAsync(cancellationToken);
                data.CopyTo(buffer);
                return data.Length;
            }
            catch (ChannelClosedException e)
            {
                return e.InnerException is null ? 0 : throw e.InnerException;
            }
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            if (Held is { } held)
            {
                await Task.WhenAny(held.Task, Disposed);
            }
            if (Refusal is { } refusal)
            {
                throw refusal;
            }
            if (Disposed.IsCompleted)
            {
                throw new IOException("mock");
            }
            lock (_lock)
            {
                _taken.AddRange(buffer.Span);
                Writes++;
            }
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Flushing.TrySetResult();
            return Flushed?.Task ?? Task.CompletedTask;
        }

        protected override void Dispose(bool disposing)
        {
            _disposed.TrySetResult();
            Coming.Writer.TryComplete(new ObjectDisposedException("mock"));
            base.Dispose(disposing);
        }
    }
}
