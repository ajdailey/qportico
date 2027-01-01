using System.Collections;
using System.Reflection;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using QPortico.App.Config;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>The measure of installed fonts for the list in the preferences.</summary>
public sealed class InstalledFontsTests
{
    private static readonly byte[] _twoWidths = Header(2);

    /// <summary>The terminal measures the chosen font again, and must come to the same result.</summary>
    [AvaloniaFact]
    public async Task It_agrees_with_the_terminal_for_the_fonts_of_this_computer()
    {
        var fonts = new InstalledFonts();
        var names = fonts.Names().Where(FontSettings.IsListed).Distinct().ToList();
        Assert.NotEmpty(names);

        // As the program does, away from the UI thread.
        var measured = await Task.Run(() => names.Where(fonts.IsFixedWidth).ToList()).Bounded();

        Assert.Equal(names.Where(CellFont.IsFixedWidth), measured);
    }

    /// <summary>The toolkit takes an opened font first for a character that another one lacks.</summary>
    [AvaloniaFact]
    public void It_opens_no_font_in_the_toolkit()
    {
        var store = FontManager.Current.SystemFonts;
        var opened = (ICollection)
            typeof(FontCollectionBase)
                .GetField("_glyphTypefaceCache", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(store)!;
        var fonts = new InstalledFonts();
        var before = opened.Count;

        foreach (var name in fonts.Names())
        {
            fonts.IsFixedWidth(name);
        }

        Assert.Equal(before, opened.Count);
    }

    [Fact]
    public void A_font_that_is_not_installed_is_none() =>
        Assert.False(new InstalledFonts().IsFixedWidth("Mock Missing Font"));

    [Fact]
    public void Each_character_has_to_be_as_wide_as_the_others()
    {
        // Glyph 1 is wide, and the last width counts for all that follow.
        byte[] widths = [2, 0, 0, 0, 1, 0, 0, 0];
        Assert.True(InstalledFonts.IsFixedWidth(_ => 5, _twoWidths, widths));
        Assert.True(InstalledFonts.IsFixedWidth(each => each, _twoWidths, widths));
        Assert.False(InstalledFonts.IsFixedWidth(_ => 0, _twoWidths, widths));

        byte[] several = [2, 0, 0, 0, 1, 0, 0, 0, 2, 0, 0, 0];
        Assert.False(
            InstalledFonts.IsFixedWidth(each => (ushort)(each == 'i' ? 1 : 2), Header(3), several)
        );
    }

    /// <summary>A damaged file can claim more than it has.</summary>
    [Fact]
    public void A_damaged_table_is_no_fixed_width_font()
    {
        Assert.False(InstalledFonts.IsFixedWidth(_ => 1, [], [1, 0, 0, 0]));
        Assert.False(InstalledFonts.IsFixedWidth(_ => 1, Header(0), [1, 0, 0, 0]));
        Assert.False(InstalledFonts.IsFixedWidth(_ => 9, Header(65535), [1, 0, 0, 0]));
        Assert.False(InstalledFonts.IsFixedWidth(_ => 1, Header(2), [1, 0, 0, 0, 1]));
        Assert.False(InstalledFonts.IsFixedWidth(_ => 1, Header(2), []));
    }

    private static byte[] Header(ushort count)
    {
        var table = new byte[36];
        (table[34], table[35]) = ((byte)(count >> 8), (byte)count);
        return table;
    }
}
