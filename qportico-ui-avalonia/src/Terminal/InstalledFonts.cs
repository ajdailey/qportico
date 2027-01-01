using System.Buffers.Binary;
using QPortico.App.View;
using SkiaSharp;

namespace QPortico.Ui.Terminal;

/// <summary>
/// Reads the installed fonts from the library that draws the text, past the toolkit: its <c>FontManager</c> keeps each
/// font it has opened, and takes one of those first for a character that the terminal's font lacks.
/// </summary>
internal sealed class InstalledFonts : IFontReader
{
    /// <summary>The tables with the widths of the glyphs.</summary>
    private const uint _header = 0x68686561;
    private const uint _widths = 0x686D7478;

    /// <summary>The largest sizes the format allows; a damaged file can claim any.</summary>
    private const int _headerSize = 36;
    private const int _largestWidths = 4 * 65536;

    /// <inheritdoc/>
    public IReadOnlyList<string> Names() => SKFontManager.Default.GetFontFamilies();

    /// <inheritdoc/>
    public bool IsFixedWidth(string family)
    {
        // The manager keeps and shares it, so there is nothing to dispose.
        var face = SKFontManager.Default.MatchFamily(family, SKFontStyle.Normal);
        return face is not null
            && Table(face, _header, _headerSize) is { } header
            && Table(face, _widths, _largestWidths) is { } widths
            && IsFixedWidth(each => face.GetGlyph(each), header, widths);
    }

    /// <summary>Compares the widths as <see cref="CellFont"/> does, in the units of the font.</summary>
    /// <param name="glyph">Returns the number of a character's glyph, 0 for none.</param>
    /// <param name="header">The table <c>hhea</c>.</param>
    /// <param name="widths">The table <c>hmtx</c>.</param>
    internal static bool IsFixedWidth(Func<char, ushort> glyph, byte[] header, byte[] widths)
    {
        if (header.Length < _headerSize)
        {
            return false;
        }
        // The last width counts for all glyphs that follow.
        var count = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(_headerSize - 2));
        int? first = null;
        foreach (var each in CellFont.Measured)
        {
            var number = glyph(each);
            var place = 4 * Math.Min(number, count - 1);
            if (number == 0 || place < 0 || place + 2 > widths.Length)
            {
                return false;
            }
            var width = BinaryPrimitives.ReadUInt16BigEndian(widths.AsSpan(place));
            if (width != (first ??= width))
            {
                return false;
            }
        }
        return true;
    }

    private static byte[]? Table(SKTypeface face, uint tag, int largest) =>
        face.GetTableSize(tag) is var size
        && size > 0
        && size <= largest
        && face.TryGetTableData(tag, out var table)
            ? table
            : null;
}
