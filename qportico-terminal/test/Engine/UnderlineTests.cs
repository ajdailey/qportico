using System.Runtime.CompilerServices;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;
using static QPortico.Core.Terminal.TerminalStyle;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The shapes and the colors of underlines, from the sequence to the frame.</summary>
public sealed class UnderlineTests
{
    private static readonly Rgb _red = TestTerminal.Colors.Palette[1];

    [Theory]
    [InlineData("4:0", None)]
    [InlineData("4:3;4:0", None)]
    [InlineData("4:1", Underline)]
    [InlineData("4:2", Underline | DoubleUnderline)]
    [InlineData("21", Underline | DoubleUnderline)]
    [InlineData("4:3", Underline | CurlyUnderline)]
    [InlineData("4:4", Underline | DottedUnderline)]
    [InlineData("4:5", Underline | DashedUnderline)]
    [InlineData("4:3;4", Underline)]
    [InlineData("4:2;4:3", Underline | CurlyUnderline)]
    [InlineData("21;4:4", Underline | DottedUnderline)]
    [InlineData("4:3;4:2;4:1", Underline)]
    [InlineData("4:3;21", Underline | DoubleUnderline)]
    [InlineData("4:3;24", None)]
    [InlineData("4:3;0", None)]
    [InlineData("4:5;4:9", Underline | DashedUnderline)]
    public void A_shape_replaces_the_one_before(string style, TerminalStyle shown)
    {
        using var terminal = new TestTerminal().Write($"\e[{style}mx");

        Assert.Equal(shown, terminal.Frame.Row(0)[0].Style);
    }

    [Theory]
    [InlineData("4;58;5;196", 0xFF0000)]
    [InlineData("4;58:5:196", 0xFF0000)]
    [InlineData("4;58;2;1;2;3", 0x010203)]
    [InlineData("4;58:2:1:2:3", 0x010203)]
    [InlineData("4;58:2::1:2:3", 0x010203)]
    [InlineData("4:3;58:2::255:255:255", 0xFFFFFF)]
    [InlineData("4:3;58:2::0:0:0", 0)]
    [InlineData("58;5;196;4", 0xFF0000)]
    [InlineData("4;58;5;196;31;42;1", 0xFF0000)]
    // It stays as it is when the text changes its color with the background or gets darker.
    [InlineData("4;58;5;196;7", 0xFF0000)]
    [InlineData("4;58;5;196;2", 0xFF0000)]
    [InlineData("21;58;5;196", 0xFF0000)]
    public void An_underline_has_a_color_of_its_own(string style, int color)
    {
        using var terminal = new TestTerminal().Write($"\e[{style}mx\e[m");

        var frame = terminal.Frame;

        Assert.Equal(new Rgb(color), Assert.Single(frame.LineColors));
        Assert.Equal(new Rgb(color), frame.LineColorOf(frame.Row(0)[0], default));
    }

    [Theory]
    [InlineData("4")]
    [InlineData("58;5;1")]
    [InlineData("4;58;5;1;59")]
    [InlineData("4;58;5;1;0;4")]
    [InlineData("4;58;5;1;24")]
    [InlineData("4;58;5;256")]
    [InlineData("4;58:2:1")]
    [InlineData("4;58;5;1;8")]
    public void Without_one_it_has_that_of_the_text(string style)
    {
        using var terminal = new TestTerminal().Write($"\e[{style}mx");

        var frame = terminal.Frame;

        Assert.Empty(frame.LineColors);
        Assert.Equal(_red, frame.LineColorOf(frame.Row(0)[0], _red));
    }

    [Fact]
    public void A_changed_color_of_the_palette_shows()
    {
        using var terminal = new TestTerminal().Write("\e[4;58;5;1mx\e]4;1;#010203\a");

        Assert.Equal(new Rgb(0x010203), Assert.Single(terminal.Frame.LineColors));
    }

    /// <summary>Equal colors share a number, however they were set.</summary>
    [Fact]
    public void Each_color_is_once_in_a_frame_and_a_frame_keeps_its_own()
    {
        using var terminal = new TestTerminal().Write(
            "\e[4;58;5;196ma\e[58;2;255;0;0mb\e[58;2;0;255;0mc\e[59md"
        );

        var frame = terminal.Frame;
        terminal.Write("\e[H\e[2J\e[m\e[4;58;2;1;2;3mx");

        Assert.Equal([new Rgb(0xFF0000), new Rgb(0x00FF00)], frame.LineColors);
        Assert.Equal<ushort>(
            [1, 1, 2, 0],
            frame.Row(0)[..4].ToArray().Select(cell => cell.LineColor)
        );
        Assert.Equal(new Rgb(0x010203), Assert.Single(terminal.Frame.LineColors));
    }

    /// <summary>In the scrollback, at another width and back.</summary>
    [Fact]
    public void Stored_and_wrapped_text_keeps_shape_and_color()
    {
        const string Styles =
            "\e[4:3;58;2;1;2;3mab\e[4:5;58;5;196mcd\e[21;59mef\e[4:4;38;2;254;253;252;58:2::251:250:249mgh";
        using var terminal = new TestTerminal(8, 2).Write(Styles + "\e[m" + new string('\n', 6));
        terminal.Emulator.Resize(new TerminalSize(3, 2));
        terminal.Emulator.Resize(new TerminalSize(8, 2));
        terminal.Emulator.ScrollTo(int.MaxValue);

        var frame = terminal.Frame;

        Assert.Equal(
            [
                (Underline | CurlyUnderline, 0x010203),
                (Underline | DashedUnderline, 0xFF0000),
                (Underline | DoubleUnderline, 0xD0D0D0),
                (Underline | DottedUnderline, 0xFBFAF9),
            ],
            Enumerable
                .Range(0, 4)
                .Select(pair => 2 * pair)
                .Select(column =>
                {
                    var cell = frame.Row(0)[column];
                    Assert.Equal(cell, frame.Row(0)[column + 1] with { Text = cell.Text });
                    return (cell.Style, frame.LineColorOf(cell, cell.Foreground).Value);
                })
        );
        Assert.Equal(new Rgb(0xFEFDFC), frame.Row(0)[6].Foreground);
    }

    [Fact]
    public void Erased_cells_have_no_underline()
    {
        using var terminal = new TestTerminal().Write("\e[4:3;58;5;1;41mxyz\e[H\e[K");

        var cell = terminal.Frame.Row(0)[0];

        Assert.Equal((None, 0, _red), (cell.Style, cell.LineColor, cell.Background));
    }

    /// <summary>
    /// More colors than numbers: the rest have the color of the text, and the memory of a frame stays bounded.
    /// </summary>
    [Fact]
    public void A_frame_has_a_most_number_of_colors()
    {
        var colors = new FrameColors();

        Assert.All(Enumerable.Range(1, FrameColors.Most), number =>
            Assert.Equal(number, colors.Number(new Rgb(number)))
        );
        Assert.Equal(0, colors.Number(new Rgb(0xFFFFFF)));
        Assert.Equal(7, colors.Number(new Rgb(7)));
        Assert.Equal(FrameColors.Most, colors.Take().Length);
        Assert.Empty(colors.Take());
        Assert.Equal(1, colors.Number(new Rgb(0xFFFFFF)));
    }

    /// <summary>Any growth here is multiplied by the cells of a scrollback or a frame.</summary>
    [Fact]
    public void A_cell_does_not_grow()
    {
        Assert.Equal(16, Unsafe.SizeOf<CellStyle>());
        Assert.Equal(24, Unsafe.SizeOf<TerminalCell>());
    }

    /// <summary>The parts of a style share words.</summary>
    [Fact]
    public void The_parts_of_a_style_do_not_touch_each_other()
    {
        const uint Color = (1 << 26) - 1;
        const uint Attributes = (1 << 12) - 1;
        var all = new CellStyle(Color, Color, Attributes, uint.MaxValue) { Line = Color };

        Check(all, Color, Color, Attributes, Color);
        Check(all with { Line = 0 }, Color, Color, Attributes, 0);
        Check(all with { Foreground = 0 }, 0, Color, Attributes, Color);
        Check(all with { Background = 0 }, Color, 0, Attributes, Color);
        Check(all with { Attributes = 0 }, Color, Color, 0, Color);
        Check(all.WithoutText, Color, Color, CellAttributes.Inverse, 0);
        Check(all.Erased, 0, Color, 0, 0);
        Assert.False(all.IsSame(all with { Line = 1 }));
        Assert.False((default(CellStyle) with { Line = 1 }).IsDefault);

        static void Check(CellStyle style, uint text, uint back, uint attributes, uint line)
        {
            Assert.Equal(text, style.Foreground);
            Assert.Equal(back, style.Background);
            Assert.Equal(attributes, style.Attributes);
            Assert.Equal(line, style.Line);
        }
    }
}
