using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The strings of the characters a frame shows, so that text that stays on the screen allocates
/// nothing. A string replaces the one that was in its place, so the size is fixed.
/// </summary>
internal sealed class TextCache
{
    /// <summary>The number of places, a power of 2.</summary>
    internal const int Size = 4096;

    private static readonly string?[] _ascii =
    [
        .. Enumerable.Range(0, 128).Select(value => value <= ' ' ? null : $"{(char)value}"),
    ];

    private readonly string?[] _strings = new string?[Size];

    /// <summary>The characters without marks, with their code points.</summary>
    private readonly (uint Value, string? Text)[] _characters = new (uint, string?)[Size];

    /// <summary>Gives the text of a cell, or null for a blank or the second half of a character.</summary>
    /// <param name="cell">The content.</param>
    /// <param name="source">What it refers to.</param>
    internal string? Get(uint cell, IRowText source)
    {
        // Asked for each cell of a frame, so what most cells hold comes first and is short.
        var value = cell & CellText.Value;
        if ((cell & (CellText.Second | CellText.Cluster)) != 0)
        {
            return (cell & CellText.Second) != 0 ? null : Cluster(cell, source);
        }
        var ascii = _ascii;
        if (value < (uint)ascii.Length)
        {
            return ascii[value];
        }
        ref var place = ref _characters[(value ^ value >> 12) & (Size - 1)];
        return place.Value == value ? place.Text : Keep(ref place, value);
    }

    private static string Keep(ref (uint Value, string? Text) place, uint value)
    {
        var text = new Rune(value).ToString();
        place = (value, text);
        return text;
    }

    private string Cluster(uint cell, IRowText source)
    {
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        Span<char> text = stackalloc char[2 * (Clusters.MostMarks + 1)];
        var length = 0;
        foreach (var scalar in scalars[..source.Read(cell, scalars)])
        {
            length += new Rune(scalar).EncodeToUtf16(text[length..]);
        }
        text = text[..length];
        // A program that aims at one place only makes its own frames allocate.
        ref var place = ref _strings[string.GetHashCode(text) & (Size - 1)];
        if (place == null || !text.SequenceEqual(place))
        {
            place = text.ToString();
        }
        return place;
    }
}
