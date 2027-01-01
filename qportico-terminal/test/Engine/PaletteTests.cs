using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

public sealed class PaletteTests
{
    [Fact]
    public void The_colors_from_16_on_are_those_of_xterm()
    {
        var palette = new Palette(TestTerminal.Colors);

        Assert.Equal(TestTerminal.Colors.Palette, Enumerable.Range(0, 16).Select(i => palette[i]));
        (int Index, int Color)[] others =
        [
            (16, 0x000000),
            (17, 0x00005F),
            (21, 0x0000FF),
            (22, 0x005F00),
            (52, 0x5F0000),
            (196, 0xFF0000),
            (231, 0xFFFFFF),
            (232, 0x080808),
            (255, 0xEEEEEE),
        ];
        Assert.All(others, other => Assert.Equal(other.Color, palette[other.Index].Value));
    }

    [Fact]
    public void New_colors_of_the_user_replace_those_of_the_program()
    {
        var palette = new Palette(TestTerminal.Colors)
        {
            [1] = new Rgb(1),
            [200] = new Rgb(2),
            Foreground = new Rgb(3),
            Background = new Rgb(4),
            Cursor = new Rgb(5),
        };
        var other = TestTerminal.Colors with { Cursor = new Rgb(6), Background = new Rgb(7) };

        palette.Start(other);

        Assert.Equal((other.Palette[1], new Rgb(0xFF00D7)), (palette[1], palette[200]));
        Assert.Equal(other.Foreground, palette.Foreground);
        Assert.Equal((new Rgb(7), new Rgb(6)), (palette.Background, palette.Cursor));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    [InlineData(17)]
    public void A_palette_has_16_colors(int count)
    {
        var colors = TestTerminal.Colors with { Palette = [.. new Rgb[count]] };

        Assert.Throws<ArgumentException>(() => new Palette(colors));
        Assert.Throws<ArgumentException>(() => new Palette(TestTerminal.Colors).Start(colors));
    }

    [Theory]
    [InlineData("rgb:f/ff/fff", 0xFFFFFF)]
    [InlineData("rgb:8/80/8000", 0x888080)]
    [InlineData("rgb:0/00/ffff", 0x0000FF)]
    [InlineData("rGB:aB/Cd/eF", 0xABCDEF)]
    [InlineData("#abc", 0xA0B0C0)]
    [InlineData("#abcdef", 0xABCDEF)]
    [InlineData("#abcdef123", 0xABDE12)]
    [InlineData("#ffff00008000", 0xFF0080)]
    [InlineData("#", null)]
    [InlineData("#12", null)]
    [InlineData("#1234567", null)]
    [InlineData("#123456789012345", null)]
    [InlineData("#+12-34", null)]
    [InlineData("# 12 34", null)]
    [InlineData("rgb:1/2", null)]
    [InlineData("rgb://", null)]
    [InlineData("rgb:1/2/", null)]
    [InlineData("rgb:1/2/3/4", null)]
    [InlineData("rgb:12345/1/1", null)]
    [InlineData("rgb:+1/ 1/1", null)]
    [InlineData("rgb", null)]
    [InlineData("rgbi:1/1/1", null)]
    [InlineData("red", null)]
    [InlineData("", null)]
    public void A_color_has_two_forms(string text, int? color) =>
        Assert.Equal(
            color is { } value ? new Rgb(value) : null,
            ColorSpec.Read(System.Text.Encoding.ASCII.GetBytes(text))
        );

    [Theory]
    [InlineData("\ec", 0x111111, 0xD0D0D0)]
    [InlineData("\e[!p", 0x111111, 0x000003)]
    [InlineData("\e]104\a", 0x111111, 0x000003)]
    [InlineData("\e]110\a", 0x000001, 0xD0D0D0)]
    [InlineData("\e]110;x\a", 0x000001, 0x000003)]
    [InlineData("\e]111\a\e]112\a", 0x000001, 0x000003)]
    [InlineData("\e[?5h\e]111\a", 0x000001, 0xD0D0D0)]
    public void A_reset_covers_these_colors(string output, int red, int text)
    {
        var palette = new TestScreen()
            .Write($"\e]4;1;#000001\a\e]10;#000003\a{output}")
            .Interpreter.Palette;

        Assert.Equal((new Rgb(red), new Rgb(text)), (palette[1], palette.Foreground));
    }

    [Fact]
    public void Each_other_color_is_set_and_reset_alone()
    {
        var screen = new TestScreen().Write("\e]10;#000001;#000002;#000003;#000004\a");
        var palette = screen.Interpreter.Palette;
        Assert.Equal(
            (1, 2, 3),
            (palette.Foreground.Value, palette.Background.Value, palette.Cursor.Value)
        );

        // Reverse mode swaps the numbers of the other two only.
        screen.Write("\e[?5h\e]112\a\e[?5l");
        Assert.Equal(
            (TestTerminal.Colors.Cursor, new Rgb(2)),
            (palette.Cursor, palette.Background)
        );
        screen.Write("\e]111\a");
        Assert.Equal(
            (TestTerminal.Colors.Background, new Rgb(1)),
            (palette.Background, palette.Foreground)
        );
    }

    /// <summary>The pair after the last one that counts changes nothing.</summary>
    [Fact]
    public void One_string_has_at_most_256_pairs()
    {
        var pairs = string.Concat(Enumerable.Repeat(";1;#fff", 255));

        var palette = new TestScreen()
            .Write($"\e]4{pairs};2;#000002;3;#000003\a")
            .Interpreter.Palette;

        Assert.Equal((2, 0x333333), (palette[2].Value, palette[3].Value));
    }
}
