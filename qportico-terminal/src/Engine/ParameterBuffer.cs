namespace QPortico.Terminal.Engine;

/// <summary>
/// Collects parameters. It has room for all that fit in <see cref="Parser.LongestSequence"/>, so
/// none is ever cut off and a sequence never acts with another meaning.
/// </summary>
internal sealed class ParameterBuffer
{
    /// <summary>The number of values, when every byte between CSI and the final one separates two.</summary>
    internal const int Capacity = Parser.LongestSequence - 2;

    /// <summary>Larger values become this one.</summary>
    internal const int LargestValue = ushort.MaxValue;

    private readonly ushort[] _values = new ushort[Capacity];
    private readonly ushort[] _starts = new ushort[Capacity];
    private int _count;
    private int _groups;

    /// <summary>What was collected; valid until the next change.</summary>
    internal Parameters View => new(_values.AsSpan(0, _count), _starts.AsSpan(0, _groups));

    /// <summary>Removes everything.</summary>
    internal void Clear() => _count = _groups = 0;

    /// <summary>Adds a digit to the last value.</summary>
    /// <param name="digit">0 to 9.</param>
    internal void Digit(int digit)
    {
        if (_count == 0)
        {
            StartGroup();
        }
        ref var value = ref _values[_count - 1];
        value = (ushort)Math.Min(value * 10 + digit, LargestValue);
    }

    /// <summary>Starts the next value.</summary>
    /// <param name="colon">True when a colon separates it, not a semicolon.</param>
    internal void Separate(bool colon)
    {
        if (_count == 0)
        {
            StartGroup();
        }
        if (colon)
        {
            _values[_count++] = 0;
        }
        else
        {
            StartGroup();
        }
    }

    private void StartGroup()
    {
        _starts[_groups++] = (ushort)_count;
        _values[_count++] = 0;
    }
}
