using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The links of the cells on both screens of one terminal. An equal link gets the same number, so
/// a program that repeats one allocates nothing. The program chooses what goes in: the table has a
/// fixed limit, and the hash has a random key, so that a program cannot choose links that all meet
/// in one place.
/// </summary>
/// <param name="capacity">The most links.</param>
internal sealed class LinkTable(int capacity = LinkTable.Capacity) : ILinkTable
{
    /// <summary>The most links, unless a test sets fewer.</summary>
    internal const int Capacity = 16_384;

    /// <summary>The most bytes of all links.</summary>
    internal const int MostBytes = 4 << 20;

    private readonly Dictionary<byte[], uint> _numbers = new(new LinkComparer());

    /// <summary>The links by number, from 1; null for a free number.</summary>
    private readonly List<byte[]?> _links = [];
    private readonly Stack<uint> _free = [];
    private long _sweptAt;
    private long _received;

    /// <summary>The number of links.</summary>
    internal int Count => _numbers.Count;

    /// <summary>The bytes of all links.</summary>
    internal int Bytes { get; private set; }

    /// <summary>The number of sweeps that made room for a link.</summary>
    internal int Sweeps { get; private set; }

    /// <summary>The number of lookups, each of which needs a hash.</summary>
    internal int Lookups { get; private set; }

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Read(uint number) => _links[(int)number - 1];

    /// <inheritdoc/>
    public uint Add(ReadOnlySpan<byte> link)
    {
        Lookups++;
        var numbers = _numbers.GetAlternateLookup<ReadOnlySpan<byte>>();
        if (numbers.TryGetValue(link, out var number))
        {
            return number;
        }
        return HasRoom(link) ? Create(link.ToArray()) : 0;
    }

    /// <summary>
    /// Finds or adds a link the program sent. A full table is swept, if the output since the last
    /// sweep is long enough to pay for it.
    /// </summary>
    /// <param name="link">The link.</param>
    /// <param name="screen">Where links are in use.</param>
    /// <param name="budget">Counts the work.</param>
    /// <returns>Its number, or 0 when the table stays full.</returns>
    internal uint Add(ReadOnlySpan<byte> link, Screen screen, WorkBudget budget)
    {
        budget.Add(WorkBudget.Link);
        _received += link.Length;
        var number = Add(link);
        if (number == 0 && TrySweep(screen, budget))
        {
            number = Add(link);
        }
        return number;
    }

    /// <inheritdoc/>
    public void Sweep(Screen screen)
    {
        if (Count == 0)
        {
            return;
        }
        var used = new bool[_links.Count + 1];
        used[screen.Style.Link] = true;
        Mark(screen.MainRows, used);
        if (screen.AlternateRows is { } alternate)
        {
            Mark(alternate, used);
        }
        for (var number = 1u; number <= _links.Count; number++)
        {
            if (!used[number] && _links[(int)number - 1] is { } link)
            {
                _numbers.Remove(link);
                _links[(int)number - 1] = null;
                _free.Push(number);
                Bytes -= link.Length;
            }
        }
    }

    /// <summary>
    /// Uses the hash of .NET for strings, which has a random key per process.
    /// <see cref="HashCode"/> makes no promise about chosen input.
    /// </summary>
    /// <param name="link">The link.</param>
    internal static int Hash(ReadOnlySpan<byte> link)
    {
        Span<char> text = stackalloc char[LinkCommand.Longest];
        // No link of a program is longer.
        var part = link[..Math.Min(link.Length, text.Length)];
        Encoding.Latin1.GetChars(part, text);
        return string.GetHashCode(text[..part.Length]);
    }

    private bool HasRoom(ReadOnlySpan<byte> link) =>
        Count < capacity && Bytes + link.Length <= MostBytes;

    private uint Create(byte[] link)
    {
        if (_free.TryPop(out var number))
        {
            _links[(int)number - 1] = link;
        }
        else
        {
            _links.Add(link);
            number = (uint)_links.Count;
        }
        _numbers.Add(link, number);
        Bytes += link.Length;
        return number;
    }

    /// <summary>
    /// Sweeps when enough output came since the last time, as <see cref="Clusters"/> does. The
    /// links count too, because long ones fill the table with little text.
    /// </summary>
    private bool TrySweep(Screen screen, WorkBudget budget)
    {
        var steps =
            screen.Columns * screen.Lines * (screen.AlternateRows == null ? 1 : 2) + capacity;
        var output = screen.Clusters.Printed + _received;
        if (Sweeps > 0 && (output - _sweptAt) * Clusters.SweepPerCharacter < steps)
        {
            return false;
        }
        _sweptAt = output;
        Sweeps++;
        budget.Add(steps);
        Sweep(screen);
        return true;
    }

    private static void Mark(Grid rows, bool[] used)
    {
        for (var line = 0; line < rows.Lines; line++)
        {
            foreach (var style in rows[line].Style)
            {
                used[style.Link] = true;
            }
        }
    }

    private sealed class LinkComparer
        : IEqualityComparer<byte[]>,
            IAlternateEqualityComparer<ReadOnlySpan<byte>, byte[]>
    {
        public bool Equals(byte[]? x, byte[]? y) => x.AsSpan().SequenceEqual(y);

        public bool Equals(ReadOnlySpan<byte> alternate, byte[] other) =>
            alternate.SequenceEqual(other);

        public int GetHashCode(byte[] link) => GetHashCode(link.AsSpan());

        public int GetHashCode(ReadOnlySpan<byte> alternate) => Hash(alternate);

        public byte[] Create(ReadOnlySpan<byte> alternate) => alternate.ToArray();
    }
}
