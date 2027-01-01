using Avalonia.Headless.XUnit;
using Avalonia.Media;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>Fonts of the running system, as each has others.</summary>
public sealed class CellFontTests
{
    [AvaloniaFact]
    public void The_platforms_font_is_fixed_width() =>
        Assert.True(CellFont.IsFixedWidth(string.Join(',', OsTraits.Current.TerminalFonts)));

    /// <summary>They have none of the measured letters, so all of them have the same width.</summary>
    [AvaloniaFact]
    public void A_font_without_letters_is_not_fixed_width()
    {
        var symbols = Installed(face => !face.CharacterToGlyphMap.TryGetGlyph('W', out _));
        Assert.SkipWhen(symbols is null, "Every font of this system has letters.");

        Assert.False(CellFont.IsFixedWidth(symbols!));
    }

    [AvaloniaFact]
    public void Letters_of_a_proportional_font_stay_in_their_cells()
    {
        var family = Installed(face => Advance(face, 'W') > Advance(face, '0'));
        Assert.SkipWhen(family is null, "This system has no proportional font.");
        Assert.False(CellFont.IsFixedWidth(family!));
        var font = new CellFont([family!], 40, 1);

        foreach (var letter in new[] { "W", "m", "i", "0" })
        {
            var glyph = font.Glyph(letter, TerminalStyle.None, 1)!;
            var width =
                Advance(glyph.Face, letter[0]) * glyph.Size / glyph.Face.Metrics.DesignEmHeight;

            Assert.InRange(glyph.Left, -0.01, font.Width);
            Assert.InRange(glyph.Left + width, 0, font.Width + 0.01);
        }
    }

    private static string? Installed(Func<GlyphTypeface, bool> suits) =>
        FontManager
            .Current.SystemFonts.Select(family => family.Name)
            .FirstOrDefault(name =>
                FontManager.Current.TryGetGlyphTypeface(new Typeface(name), out var face)
                && suits(face)
            );

    private static int Advance(GlyphTypeface face, char letter) =>
        face.CharacterToGlyphMap.TryGetGlyph(letter, out var glyph)
        && face.TryGetHorizontalGlyphAdvance(glyph, out var advance)
            ? advance
            : 0;
}
