using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// Bytes in the order they came, packed into segments: many small additions take no more memory than one
/// large one. Its owner guards it.
/// </summary>
internal sealed class ByteQueue
{
    internal const int SegmentSize = 32 * 1024;

    private readonly Queue<byte[]> _segments = [];
    private byte[]? _last;

    /// <summary>Saves an allocation for each segment while data flows.</summary>
    private byte[]? _spare;

    /// <summary>Where the first segment's data starts.</summary>
    private int _start;

    /// <summary>Where the last segment's data ends.</summary>
    private int _end;

    /// <summary>The memory it holds.</summary>
    internal int Capacity => (_segments.Count + (_spare is null ? 0 : 1)) * SegmentSize;

    internal void Add(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            if (_last is null || _end == SegmentSize)
            {
                _last = _spare ?? new byte[SegmentSize];
                _spare = null;
                _end = 0;
                _segments.Enqueue(_last);
            }
            var count = Math.Min(data.Length, SegmentSize - _end);
            data[..count].CopyTo(_last.AsSpan(_end));
            _end += count;
            data = data[count..];
        }
    }

    /// <summary>Takes bytes; there must be as many as asked for.</summary>
    internal void Take(Span<byte> target)
    {
        while (!target.IsEmpty)
        {
            var first = _segments.Peek();
            var end = first == _last ? _end : SegmentSize;
            var count = Math.Min(target.Length, end - _start);
            first.AsSpan(_start, count).CopyTo(target);
            _start += count;
            target = target[count..];
            if (_start < end)
            {
                continue;
            }
            _start = 0;
            if (first == _last)
            {
                _end = 0;
            }
            else
            {
                Release(_segments.Dequeue());
            }
        }
    }

    /// <summary>Drops and clears everything: it can be what a program printed.</summary>
    internal void Clear()
    {
        foreach (var segment in _segments)
        {
            Secret.Clear(segment);
        }
        _segments.Clear();
        if (_spare is not null)
        {
            Secret.Clear(_spare);
        }
        (_last, _spare, _start, _end) = (null, null, 0, 0);
    }

    private void Release(byte[] segment)
    {
        if (_spare is null)
        {
            _spare = segment;
        }
        else
        {
            Secret.Clear(segment);
        }
    }
}
