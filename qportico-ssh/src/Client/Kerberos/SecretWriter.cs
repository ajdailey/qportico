using System.Buffers;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Kerberos;

/// <summary>Takes what a library writes into a buffer of ours. It never grows, so no copy is left behind.</summary>
internal sealed class SecretWriter(int capacity) : IBufferWriter<byte>, IDisposable
{
    private readonly Secret _buffer = new(capacity);
    private int _length;

    internal ReadOnlySpan<byte> Written => _buffer.Span[.._length];

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, capacity - _length);
        _length += count;
    }

    /// <exception cref="IOException">There is not enough room.</exception>
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        return capacity - _length >= Math.Max(sizeHint, 1)
            ? _buffer.Array.AsMemory(_length)
            : throw new IOException($"The system writes more than {capacity} bytes.");
    }

    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;

    public void Dispose() => _buffer.Dispose();
}
