using System.Globalization;
using System.Text;
using Avalonia.Media;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>
/// A font at one size and scale: the size of a cell, and the glyph of each character. The grid
/// comes from the font alone, in whole pixels; a character another font has to draw is shrunk to
/// its cells, and so is each one when the system has no fixed-width font. For the UI thread.
/// </summary>
internal sealed class CellFont
{
    private const int _styles = 4;

    /// <summary>A narrow, a wide and two other characters, which are equally wide in a fixed-width font.</summary>
    internal const string Measured = "iW0.";

    private readonly Dictionary<(int Character, int Style, int Width), CellGlyph> _others = [];
    private readonly CellGlyph?[] _ascii = new CellGlyph?[_styles * 128];
    private readonly GlyphTypeface?[] _faces = new GlyphTypeface?[_styles];
    private readonly FontFamily _family;
    private readonly bool _isFixed;

    /// <summary>Measures a font.</summary>
    /// <param name="families">The families to try, in order.</param>
    /// <param name="size">The size in the toolkit's units.</param>
    /// <param name="scaling">The pixels in a unit.</param>
    internal CellFont(IEnumerable<string> families, double size, double scaling)
    {
        _family = new FontFamily(string.Join(',', families));
        Size = size;
        Scaling = scaling;
        var face = Face(0);
        _isFixed = IsFixedWidth(face);
        var metrics = face.Metrics;
        var unit = size * scaling / metrics.DesignEmHeight;
        var advance = Advance(face, face.CharacterToGlyphMap.GetGlyph('0')) * scaling;
        PixelWidth = Math.Max(1, (int)Math.Round(advance));
        // The distance to the baseline is negative.
        var ascent = -metrics.Ascent * unit;
        var height = ascent + ((metrics.Descent + metrics.LineGap) * unit);
        PixelHeight = Math.Max(1, (int)Math.Ceiling(height - 0.01));
        PixelLine = Math.Max(1, (int)Math.Round(PixelWidth / 8.0));
        var baseline = Math.Round((metrics.LineGap * unit / 2) + ascent);
        Baseline = baseline / scaling;
        UnderlineTop =
            Math.Min(baseline + Math.Max(1, PixelLine), PixelHeight - PixelLine) / scaling;
        StrikethroughTop = Math.Round(baseline - (ascent * 0.3)) / scaling;
    }

    /// <summary>The font size in the toolkit's units.</summary>
    internal double Size { get; }

    /// <summary>The pixels in a unit.</summary>
    internal double Scaling { get; }

    /// <summary>The width of a cell in pixels.</summary>
    internal int PixelWidth { get; }

    /// <summary>The height of a cell in pixels.</summary>
    internal int PixelHeight { get; }

    /// <summary>The size of a cell in pixels.</summary>
    internal CellPixels Pixels => new(PixelWidth, PixelHeight);

    /// <summary>The thickness of a thin line in pixels.</summary>
    internal int PixelLine { get; }

    /// <summary>The width of a cell.</summary>
    internal double Width => PixelWidth / Scaling;

    /// <summary>The height of a cell.</summary>
    internal double Height => PixelHeight / Scaling;

    /// <summary>The thickness of a thin line.</summary>
    internal double Line => PixelLine / Scaling;

    /// <summary>The distance from the top of a cell to the baseline.</summary>
    internal double Baseline { get; }

    /// <summary>The distance from the top of a cell to its underline.</summary>
    internal double UnderlineTop { get; }

    /// <summary>The distance from the top of a cell to its strikethrough.</summary>
    internal double StrikethroughTop { get; }

    /// <summary>
    /// Tells whether all letters of a font are equally wide. A missing one is judged by the font
    /// the toolkit takes instead.
    /// </summary>
    /// <param name="family">The family.</param>
    internal static bool IsFixedWidth(string family) =>
        FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out var face)
        && IsFixedWidth(face);

    /// <summary>
    /// Measures <see cref="Measured"/>, which it must have. The font's own mark
    /// is not used: fonts with double-width characters often lack it.
    /// </summary>
    private static bool IsFixedWidth(GlyphTypeface face)
    {
        int? first = null;
        foreach (var each in Measured)
        {
            if (
                !face.CharacterToGlyphMap.TryGetGlyph(each, out var glyph)
                || !face.TryGetHorizontalGlyphAdvance(glyph, out var width)
                || width != (first ??= width)
            )
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The typeface of a style.</summary>
    /// <param name="style">The style.</param>
    internal Typeface Typeface(TerminalStyle style) =>
        new(
            _family,
            style.HasFlag(TerminalStyle.Italic) ? FontStyle.Italic : FontStyle.Normal,
            style.HasFlag(TerminalStyle.Bold) ? FontWeight.Bold : FontWeight.Normal
        );

    /// <summary>
    /// Returns the glyph of a character, or null when it is more than one code point, which needs
    /// shaping.
    /// </summary>
    /// <param name="text">The character, with its marks.</param>
    /// <param name="style">The style; only bold and italic count.</param>
    /// <param name="width">Its columns.</param>
    internal CellGlyph? Glyph(string text, TerminalStyle style, int width)
    {
        var index = (int)style & (_styles - 1);
        if (text.Length == 1 && text[0] < 128)
        {
            return _ascii[(index * 128) + text[0]] ??= Find(text[0], index, width);
        }
        if (
            Rune.DecodeFromUtf16(text, out var rune, out var used)
                != System.Buffers.OperationStatus.Done
            || used != text.Length
        )
        {
            return null;
        }
        var key = (rune.Value, index, width);
        if (!_others.TryGetValue(key, out var glyph))
        {
            // Bounded by the characters of Unicode; a glyph is a few words.
            glyph = Find(rune.Value, index, width);
            _others.Add(key, glyph);
        }
        return glyph;
    }

    private CellGlyph Find(int character, int style, int width)
    {
        var face = Face(style);
        if (face.CharacterToGlyphMap.TryGetGlyph(character, out var glyph))
        {
            return _isFixed ? new CellGlyph(face, glyph, Size, 0) : Fit(face, glyph, width);
        }
        var typeface = Typeface((TerminalStyle)style);
        if (
            !FontManager.Current.TryMatchCharacter(
                character,
                typeface.Style,
                typeface.Weight,
                typeface.Stretch,
                _family,
                CultureInfo.CurrentCulture,
                out var match
            )
            || !FontManager.Current.TryGetGlyphTypeface(match, out var other)
            || !other.CharacterToGlyphMap.TryGetGlyph(character, out glyph)
        )
        {
            // Glyph 0 is the font's box for a missing character.
            return new CellGlyph(face, 0, Size, 0);
        }
        return Fit(other, glyph, width);
    }

    /// <summary>Centers a glyph in its cells, smaller when it is wider than they are.</summary>
    private CellGlyph Fit(GlyphTypeface face, ushort glyph, int width)
    {
        var room = width * Width;
        var advance = Advance(face, glyph);
        var scale = advance > room ? room / advance : 1;
        return new CellGlyph(face, glyph, Size * scale, (room - (advance * scale)) / 2);
    }

    private double Advance(GlyphTypeface face, ushort glyph) =>
        face.TryGetHorizontalGlyphAdvance(glyph, out var advance)
            ? advance * Size / face.Metrics.DesignEmHeight
            : Size / 2;

    private GlyphTypeface Face(int style) =>
        _faces[style] ??= FontManager.Current.TryGetGlyphTypeface(
            Typeface((TerminalStyle)style),
            out var face
        )
            ? face
            : throw new InvalidOperationException("The system has no font");
}

/// <summary>A glyph for a cell.</summary>
/// <param name="Face">Its font.</param>
/// <param name="Index">Its index in the font.</param>
/// <param name="Size">The font size.</param>
/// <param name="Left">The distance from the left of the cell.</param>
internal sealed record CellGlyph(GlyphTypeface Face, ushort Index, double Size, double Left);
