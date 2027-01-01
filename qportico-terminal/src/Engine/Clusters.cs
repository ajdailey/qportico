using System.Numerics;
using System.Security.Cryptography;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The characters with combining marks of one terminal. An entry is a content, a code point or
/// another entry, and one mark, so equal clusters share an entry. The program chooses what goes in:
/// the table does not grow past its capacity, and random factors in the hash keep a program from
/// choosing entries that all meet in one place.
/// </summary>
internal sealed class Clusters
{
    /// <summary>The most entries.</summary>
    internal const int Capacity = 65_536;

    /// <summary>The most marks of one character.</summary>
    internal const int MostMarks = 16;

    /// <summary>
    /// A sweep looks at every cell and every entry. This many of them must stand against each
    /// character printed since the last one, at most.
    /// </summary>
    internal const int SweepPerCharacter = 8;

    private const int FirstSize = 64;
    private const int MarkBits = 21;
    private const int DepthShift = 43;
    private const uint Content = CellText.Cluster | CellText.Value;
    private const ulong Key = (1UL << DepthShift) - 1;
    private const int None = -1;

    private readonly ulong _factor = RandomFactor();
    private readonly ulong _secondFactor = RandomFactor();

    /// <summary>The mark in bits 0 to 20, the content above it, then the number of marks.</summary>
    private ulong[] _entries = new ulong[FirstSize];

    /// <summary>The next entry with the same hash, or of the free ones.</summary>
    private int[] _next = new int[FirstSize];
    private int[] _first = Empty(FirstSize);
    private int _reached;
    private int _free = None;
    private long _sweptAt;

    /// <summary>The number of entries in use.</summary>
    internal int Count { get; private set; }

    /// <summary>The number of sweeps so far.</summary>
    internal int Sweeps { get; private set; }

    /// <summary>The most entries one lookup can pass; a test keeps it small.</summary>
    internal int LongestChain
    {
        get
        {
            var longest = 0;
            foreach (var first in _first)
            {
                var length = 0;
                for (var entry = first; entry != None; entry = _next[entry])
                {
                    length++;
                }
                longest = Math.Max(longest, length);
            }
            return longest;
        }
    }

    /// <summary>All characters printed so far, which pay for the next sweep.</summary>
    internal long Printed { get; private set; }

    /// <summary>Counts printed characters.</summary>
    /// <param name="characters">The number.</param>
    internal void CountPrinted(int characters) => Printed += characters;

    /// <summary>Adds a mark to a character.</summary>
    /// <param name="text">The content of its cell on the screen, which is not blank.</param>
    /// <param name="mark">The code point of the mark.</param>
    /// <param name="screen">Where entries are in use, to find those that are not.</param>
    /// <param name="budget">Counts the work of a sweep.</param>
    /// <returns>The new content; the same when the character or the table is full.</returns>
    internal uint Add(uint text, int mark, Screen screen, WorkBudget budget)
    {
        var depth = Depth(text) + 1;
        if (depth > MostMarks)
        {
            return text;
        }
        var key = (ulong)(text & Content) << MarkBits | (uint)mark;
        var entry = Find(key);
        if (entry == None)
        {
            if (Count == Capacity && !TrySweep(screen, budget))
            {
                return text;
            }
            entry = Create(key | (ulong)depth << DepthShift);
        }
        return text & ~Content | CellText.Cluster | (uint)entry;
    }

    /// <summary>Gives the code points of a cell's content.</summary>
    /// <param name="text">The content, which is not blank.</param>
    /// <param name="scalars">Room for the character and <see cref="MostMarks"/> marks.</param>
    /// <returns>The number of code points.</returns>
    internal int Read(uint text, Span<int> scalars)
    {
        var count = Depth(text) + 1;
        for (var at = count - 1; at > 0; at--)
        {
            var entry = _entries[text & CellText.Value];
            scalars[at] = (int)(entry & CellText.Value);
            text = (uint)(entry >> MarkBits) & Content;
        }
        scalars[0] = (int)(text & CellText.Value);
        return count;
    }

    /// <summary>
    /// Adds a character with marks while its row is not on the screen, where a sweep would not see
    /// it. A full table therefore drops marks.
    /// </summary>
    /// <param name="scalars">The character and its marks.</param>
    /// <param name="width">The width flags of the cell.</param>
    /// <returns>The content of the cell.</returns>
    internal uint Restore(ReadOnlySpan<int> scalars, uint width)
    {
        var text = (uint)scalars[0] | width;
        foreach (var mark in scalars[1..])
        {
            var key = (ulong)(text & Content) << MarkBits | (uint)mark;
            var entry = Find(key);
            if (entry == None)
            {
                if (Count == Capacity)
                {
                    break;
                }
                entry = Create(key | (ulong)(Depth(text) + 1) << DepthShift);
            }
            text = width | CellText.Cluster | (uint)entry;
        }
        return text;
    }

    private int Depth(uint text) =>
        (text & CellText.Cluster) == 0 ? 0 : (int)(_entries[text & CellText.Value] >> DepthShift);

    private int Find(ulong key)
    {
        var entry = _first[Hash(key)];
        while (entry != None && (_entries[entry] & Key) != key)
        {
            entry = _next[entry];
        }
        return entry;
    }

    /// <summary>
    /// Multiplies by a secret and takes the high bits. The second round spreads keys that differ by
    /// a constant step, as those of neighboring characters do.
    /// </summary>
    private int Hash(ulong key)
    {
        var hash = key * _factor;
        hash = (hash ^ hash >> 32) * _secondFactor;
        return (int)(hash >> (64 - BitOperations.Log2((uint)_first.Length)));
    }

    private int Create(ulong value)
    {
        var entry = _free;
        if (entry != None)
        {
            _free = _next[entry];
        }
        else
        {
            if (_reached == _entries.Length)
            {
                Grow();
            }
            entry = _reached++;
        }
        _entries[entry] = value;
        Link(entry);
        Count++;
        return entry;
    }

    private void Link(int entry)
    {
        ref var first = ref _first[Hash(_entries[entry] & Key)];
        _next[entry] = first;
        first = entry;
    }

    /// <summary>Doubles the table. Only a table without free entries grows.</summary>
    private void Grow()
    {
        var size = _entries.Length * 2;
        Array.Resize(ref _entries, size);
        Array.Resize(ref _next, size);
        _first = Empty(size);
        for (var entry = 0; entry < _reached; entry++)
        {
            Link(entry);
        }
    }

    /// <summary>Frees the entries no cell uses.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="budget">Counts the cells and entries.</param>
    /// <returns>True when an entry is free.</returns>
    private bool TrySweep(Screen screen, WorkBudget budget)
    {
        var cells = screen.Columns * screen.Lines * (screen.AlternateRows == null ? 1 : 2);
        if (Sweeps > 0 && (Printed - _sweptAt) * SweepPerCharacter < cells + Capacity)
        {
            return false;
        }
        _sweptAt = Printed;
        Sweeps++;
        budget.Add(cells + Capacity);
        Sweep(screen);
        return _free != None;
    }

    /// <summary>
    /// Frees the entries no cell uses, whatever was printed. The caller limits how often.
    /// </summary>
    /// <param name="screen">The screen.</param>
    internal void Sweep(Screen screen)
    {
        var used = new bool[_reached];
        Mark(screen.MainRows, used);
        if (screen.AlternateRows is { } alternate)
        {
            Mark(alternate, used);
        }
        Array.Fill(_first, None);
        Count = 0;
        _free = None;
        for (var entry = _reached - 1; entry >= 0; entry--)
        {
            if (used[entry])
            {
                Link(entry);
                Count++;
            }
            else
            {
                _next[entry] = _free;
                _free = entry;
            }
        }
    }

    private void Mark(Grid rows, bool[] used)
    {
        for (var line = 0; line < rows.Lines; line++)
        {
            foreach (var text in rows[line].Text)
            {
                Mark(text, used);
            }
        }
    }

    private void Mark(uint text, bool[] used)
    {
        while ((text & CellText.Cluster) != 0 && !used[text & CellText.Value])
        {
            used[text & CellText.Value] = true;
            text = (uint)(_entries[text & CellText.Value] >> MarkBits) & Content;
        }
    }

    private static ulong RandomFactor() =>
        BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(sizeof(ulong))) | 1;

    private static int[] Empty(int size)
    {
        var entries = new int[size];
        Array.Fill(entries, None);
        return entries;
    }
}
