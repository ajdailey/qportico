using System.Runtime.InteropServices;

namespace QPortico.Terminal.Engine;

/// <summary>The colors of one picture and their numbers.</summary>
internal sealed class ColorTable
{
    /// <summary>The number of a pixel that is not painted.</summary>
    internal const ushort Transparent = 0;

    /// <summary>The colors of a picture.</summary>
    internal const int Most = ushort.MaxValue;

    private readonly Dictionary<uint, ushort> _known = new(new ColorComparer());
    private readonly List<uint> _colors = [Transparent];

    /// <summary>Creates a table without colors.</summary>
    internal ColorTable() { }

    /// <summary>Creates a table that continues another one.</summary>
    /// <param name="colors">What <see cref="ToArray"/> of the other one gave.</param>
    internal ColorTable(ReadOnlySpan<uint> colors)
    {
        foreach (var color in colors[1..])
        {
            Find(color);
        }
    }

    /// <summary>The entries, the one for <see cref="Transparent"/> included.</summary>
    internal int Count => _colors.Count;

    /// <summary>True when it takes no further color.</summary>
    internal bool IsFull => _colors.Count > Most;

    /// <summary>Tells whether a color has a number.</summary>
    /// <param name="color">The color as 0xAARRGGBB.</param>
    internal bool Has(uint color) => _known.ContainsKey(color);

    /// <summary>Gives the number of a color, a new one if necessary.</summary>
    /// <param name="color">The color as 0xAARRGGBB.</param>
    /// <returns><see cref="Transparent"/> when the color is new and the table is full.</returns>
    internal ushort Find(uint color)
    {
        if (_known.TryGetValue(color, out var number) || IsFull)
        {
            return number;
        }
        number = (ushort)_colors.Count;
        _colors.Add(color);
        _known.Add(color, number);
        return number;
    }

    /// <summary>The color of each number; 0 for <see cref="Transparent"/>.</summary>
    internal uint[] ToArray() => [.. _colors];

    /// <summary>
    /// Hashes with the seed of the process. The value itself as the hash would let a picture choose
    /// colors that collide.
    /// </summary>
    private sealed class ColorComparer : IEqualityComparer<uint>
    {
        public bool Equals(uint x, uint y) => x == y;

        public int GetHashCode(uint color) =>
            string.GetHashCode(MemoryMarshal.Cast<uint, char>(new ReadOnlySpan<uint>(in color)));
    }
}
