using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class ColorTests : ContractTests
{
    private static readonly Rgb _foreground = TestTerminal.Colors.Foreground;
    private static readonly Rgb _background = TestTerminal.Colors.Background;

    [Theory]
    [InlineData("31", 0x111111)]
    [InlineData("1;31", 0x111111)]
    [InlineData("97", 0xFFFFFF)]
    [InlineData("38;5;2", 0x222222)]
    [InlineData("38;5;196", 0xFF0000)]
    [InlineData("38;5;255", 0xEEEEEE)]
    [InlineData("38;2;1;2;3", 0x010203)]
    [InlineData("38:2::1:2:3", 0x010203)]
    [InlineData("38;5;58", 0x5F5F00)]
    [InlineData("58;5;9;31", 0x111111)]
    [InlineData("58;2;9;9;9;31", 0x111111)]
    [InlineData("58:2::9:9:9;31", 0x111111)]
    public void Text_colors_are_resolved(string attributes, int color)
    {
        using var terminal = Create();

        var cell = terminal.Write($"\e[{attributes}mx").Cell(0, 0);

        Assert.Equal(new Rgb(color), cell.Foreground);
        Assert.Equal(_background, cell.Background);
    }

    [Theory]
    [InlineData("41", 0x111111)]
    [InlineData("107", 0xFFFFFF)]
    [InlineData("48;5;21", 0x0000FF)]
    [InlineData("48;2;1;2;3", 0x010203)]
    public void Background_colors_are_resolved(string attributes, int color)
    {
        using var terminal = Create();

        var cell = terminal.Write($"\e[{attributes}m ").Cell(0, 0);

        Assert.Equal((null, new Rgb(color)), (cell.Text, cell.Background));
    }

    [Theory]
    [InlineData("1", TerminalStyle.Bold)]
    [InlineData("3", TerminalStyle.Italic)]
    [InlineData("4", TerminalStyle.Underline)]
    [InlineData("4;24", TerminalStyle.None)]
    [InlineData("9", TerminalStyle.Strikethrough)]
    [InlineData("53", TerminalStyle.Overline)]
    [InlineData("1;3;4", TerminalStyle.Bold | TerminalStyle.Italic | TerminalStyle.Underline)]
    public void Styles_are_reported(string attributes, TerminalStyle style)
    {
        using var terminal = Create();

        Assert.Equal(style, terminal.Write($"\e[{attributes}mx").Cell(0, 0).Style);
    }

    [Fact]
    public void Inverse_swaps_the_colors()
    {
        using var terminal = Create();

        var cell = terminal.Write("\e[7mx").Cell(0, 0);

        Assert.Equal((_background, _foreground), (cell.Foreground, cell.Background));
    }

    [Fact]
    public void Dim_text_is_halfway_to_its_background()
    {
        using var terminal = Create();

        Assert.Equal(new Rgb(0x707070), terminal.Write("\e[2mx").Cell(0, 0).Foreground);
        Assert.Equal(new Rgb(0x707070), terminal.Write("\e[7my").Cell(1, 0).Foreground);
    }

    [Fact]
    public void Reverse_screen_mode_swaps_the_default_colors()
    {
        using var terminal = Create();

        var frame = terminal.Write("\e[?5hx\e[31my").Frame;

        Assert.Equal((_background, _foreground), (frame.Foreground, frame.Background));
        Assert.Equal(_background, frame.Row(0)[0].Foreground);
        Assert.Equal(new Rgb(0x111111), frame.Row(0)[1].Foreground);
        Assert.Equal(_foreground, frame.Row(4)[19].Background);
    }

    [Fact]
    public void Hidden_text_is_blank_on_the_screen_and_when_copied()
    {
        using var terminal = Create(rows: 1);

        terminal.Write("a\e[8;4msecret\e[mb");
        terminal.Emulator.SelectAll();

        Assert.Equal("a      b", terminal.Screen());
        Assert.Equal(TerminalStyle.None, terminal.Cell(1, 0).Style);
        Assert.Equal("a      b", terminal.SelectedText());
    }

    [Fact]
    public void The_program_changes_colors_until_new_ones_are_set()
    {
        using var terminal = Create();

        terminal.Write("\e]4;1;rgb:12/34/56\a\e]10;#000001\a\e]11;#000002\a\e]12;#000003\a\e[31mx");
        var frame = terminal.Frame;
        Assert.Equal(new Rgb(0x123456), frame.Row(0)[0].Foreground);
        Assert.Equal((new Rgb(1), new Rgb(2)), (frame.Foreground, frame.Background));
        Assert.Equal(new Rgb(3), frame.Cursor.Color);

        var colors = TestTerminal.Colors with { Background = new Rgb(0xFFFFFF) };
        terminal.Emulator.SetColors(colors);
        frame = terminal.Frame;
        Assert.Equal(new Rgb(0x111111), frame.Row(0)[0].Foreground);
        Assert.Equal((colors.Foreground, colors.Background), (frame.Foreground, frame.Background));
        Assert.Equal(colors.Cursor, frame.Cursor.Color);
    }

    [Fact]
    public void The_same_colors_set_again_reset_the_program_ones()
    {
        using var terminal = Create();
        terminal.Write("\e]11;#ffffff\a");

        terminal.Emulator.SetColors(TestTerminal.Colors);

        Assert.Equal(_background, terminal.Frame.Background);
    }

    [Theory]
    [InlineData("\e]104;1\a")]
    [InlineData("\e]104\a")]
    public void The_program_resets_its_colors(string reset)
    {
        using var terminal = Create();

        terminal.Write($"\e]4;1;#123456\a{reset}\e[31mx");

        Assert.Equal(new Rgb(0x111111), terminal.Cell(0, 0).Foreground);
    }

    [Fact]
    public void Color_queries_are_answered_with_the_terminator_they_came_with()
    {
        using var terminal = Create(answersColors: true);

        terminal.Write("\e]11;?\a");
        Assert.Equal("\e]11;rgb:1010/1010/1010\a", terminal.TakeReplies());

        terminal.Write("\e]4;15;?\e\\");
        Assert.Equal("\e]4;15;rgb:ffff/ffff/ffff\e\\", terminal.TakeReplies());
    }

    /// <summary>
    /// A shell would take the answer as input: <c>rgb:1010/1010/1010</c> can be a program beside a
    /// file that asks. The position report shows that the terminal took the query.
    /// </summary>
    [Theory]
    [InlineData("\e]4;1;?\a")]
    [InlineData("\e]10;?\e\\")]
    [InlineData("\e]11;?\a")]
    [InlineData("\e]12;?\a")]
    public void Colors_are_not_answered_unless_allowed(string query)
    {
        foreach (var screen in new[] { "", "\e[?1049h" })
        {
            using var terminal = Create();

            terminal.Write(screen + query + "\e[H\e[6n");

            Assert.Equal("\e[1;1R", terminal.TakeReplies());
        }
    }

    [Fact]
    public void A_query_without_an_answer_does_not_end_a_list()
    {
        using var terminal = Create();

        terminal.Write("\e]4;2;?;1;#123456\a\e]10;?;#000002\a\e[31mx");

        Assert.Equal("", terminal.TakeReplies());
        Assert.Equal(new Rgb(0x123456), terminal.Cell(0, 0).Foreground);
        Assert.Equal(new Rgb(2), terminal.Frame.Background);
    }

    [Fact]
    public void A_palette_without_16_colors_is_refused()
    {
        using var terminal = Create();

        Assert.Throws<ArgumentException>(() =>
            terminal.Emulator.SetColors(TestTerminal.Colors with { Palette = [] })
        );
    }
}
