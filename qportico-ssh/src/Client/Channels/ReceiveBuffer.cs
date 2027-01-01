namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// The output of a program that nobody has read yet. The channel guards it and keeps it within the
/// window.
/// </summary>
/// <remarks>
/// Output and error text have a queue each, and a list says how they alternate. A segment for each change
/// would let a host use 32 KB for one byte.
/// </remarks>
internal sealed class ReceiveBuffer
{
    /// <summary>
    /// The changes between output and error text it keeps. After that, new text joins the last run of its
    /// kind: it shows a little early, and nothing is lost.
    /// </summary>
    internal const int MostRuns = 1_024;

    private readonly ByteQueue _output = new();
    private readonly ByteQueue _errors = new();

    /// <summary>The lengths of the runs, as a ring. Two neighbors are never of one kind.</summary>
    private readonly int[] _runs = new int[MostRuns];

    private int _first;
    private int _count;
    private bool _firstIsError;

    internal bool IsEmpty => _count == 0;

    /// <summary>The memory it holds, without the list.</summary>
    internal int Capacity => _output.Capacity + _errors.Capacity;

    internal void Add(ReadOnlySpan<byte> data, bool isError)
    {
        if (data.IsEmpty)
        {
            return;
        }
        if (_count == 0)
        {
            _firstIsError = isError;
            _runs[At(_count++)] = 0;
        }
        else if (isError != IsError(_count - 1) && _count < MostRuns)
        {
            _runs[At(_count++)] = 0;
        }
        var last = _count - 1;
        _runs[At(isError == IsError(last) ? last : last - 1)] += data.Length;
        Queue(isError).Add(data);
    }

    /// <summary>Takes output or error text, whichever came first; not both at once.</summary>
    /// <returns>The number of bytes, 0 when it is empty, and whether they are error text.</returns>
    internal (int Count, bool IsError) Take(Span<byte> target)
    {
        if (_count == 0)
        {
            return (0, false);
        }
        var isError = _firstIsError;
        var count = Math.Min(target.Length, _runs[_first]);
        Queue(isError).Take(target[..count]);
        _runs[_first] -= count;
        if (_runs[_first] == 0)
        {
            _first = At(1);
            _count--;
            _firstIsError = !_firstIsError;
        }
        return (count, isError);
    }

    internal void Clear()
    {
        _output.Clear();
        _errors.Clear();
        _count = 0;
    }

    private ByteQueue Queue(bool isError) => isError ? _errors : _output;

    private bool IsError(int run) => _firstIsError ^ (run % 2 == 1);

    private int At(int run) => (_first + run) % MostRuns;
}
