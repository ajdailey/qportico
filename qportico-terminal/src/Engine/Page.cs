namespace QPortico.Terminal.Engine;

/// <summary>
/// A block of memory with packed rows. The rows start at the front; where each one starts is stored
/// from the end backwards, so a page needs no memory beside its own.
/// </summary>
internal sealed class Page
{
    /// <summary>The size in words of 32 bits.</summary>
    internal const int Words = 65_536;

    /// <summary>The size in bytes.</summary>
    internal const int Bytes = Words * sizeof(uint);

    private readonly uint[] _words = new uint[Words];
    private int _used;

    /// <summary>The width of the rows.</summary>
    internal int Columns { get; private set; }

    /// <summary>The number of the first row.</summary>
    internal long First { get; private set; }

    /// <summary>The number after the one of the last row.</summary>
    internal long End { get; private set; }

    /// <summary>A packed row, followed by other words.</summary>
    /// <param name="number">The number of the row, which must be here.</param>
    internal Span<uint> this[long number] => _words.AsSpan((int)_words[Slot(number)].._used);

    /// <summary>The words of a row.</summary>
    /// <param name="number">The number of the row, which must be here.</param>
    internal int Length(long number) =>
        (number + 1 < End ? (int)_words[Slot(number + 1)] : _used) - (int)_words[Slot(number)];

    /// <summary>Forgets all rows.</summary>
    /// <param name="first">The number the next row gets.</param>
    /// <param name="columns">The width of the next rows.</param>
    internal void Reset(long first, int columns)
    {
        First = End = first;
        Columns = columns;
        _used = 0;
    }

    /// <summary>Gives the rows other numbers.</summary>
    /// <param name="distance">What is added to each number.</param>
    internal void Renumber(long distance) => (First, End) = (First + distance, End + distance);

    /// <summary>Adds a row.</summary>
    /// <param name="packed">The row, at most <see cref="PackedRow.Most"/> words.</param>
    /// <returns>False when it does not fit; an empty page takes every row.</returns>
    internal bool TryAdd(ReadOnlySpan<uint> packed)
    {
        var slot = Slot(End);
        if (_used + packed.Length > slot)
        {
            return false;
        }
        packed.CopyTo(_words.AsSpan(_used));
        _words[slot] = (uint)_used;
        _used += packed.Length;
        End++;
        return true;
    }

    /// <summary>Removes the newest rows.</summary>
    /// <param name="end">The number of the first row to remove, which must be here.</param>
    internal void Truncate(long end)
    {
        _used = (int)_words[Slot(end)];
        End = end;
    }

    private int Slot(long number) => Words - 1 - (int)(number - First);
}
