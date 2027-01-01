using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

/// <summary>The reset of the user that keeps the text, after a program ended without tidying up.</summary>
public sealed class ResetTests : ContractTests
{
    private static readonly TerminalKeyPress _interrupt = new(
        TerminalKey.Character,
        TerminalModifiers.Control,
        "c",
        "c"
    );

    [Fact]
    public void The_scrollback_the_text_and_the_cursor_stay()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write("1\r\n2\r\n3\r\n$ x");
        var before = terminal.Frame;
        terminal.Emulator.ScrollTo(2);

        Reset(terminal);

        var frame = terminal.Frame;
        Assert.Equal((2, 0), (frame.ScrollbackRows, frame.ScrollOffset));
        Assert.Equal("3|$ x", terminal.Screen());
        Assert.Equal(before.Cursor, frame.Cursor);
        Assert.Equal("3|$ xy", terminal.Write("y").Screen());
    }

    /// <summary>Each of these changes what a key, a paste, the focus or the mouse sends.</summary>
    [Theory]
    [InlineData("\e[>1u")]
    [InlineData("\e[=31u\e[>31u\e[>31u")]
    [InlineData("\e[>4;2m")]
    [InlineData("\e[?1049h\e[>1u\e[>4;2m")]
    [InlineData("\e[?1h\e=\e[20h")]
    [InlineData("\e[?1000h\e[?1006h\e[?1004h\e[?2004h")]
    [InlineData("\e[?9h")]
    [InlineData("\e[?1003h")]
    public void Input_has_its_usual_form(string output)
    {
        using var usual = Create();
        using var terminal = Create();
        terminal.Write(output);
        Send(terminal);
        Send(usual);
        Assert.NotEqual(usual.TakeInput(), terminal.TakeInput());

        Reset(terminal);

        Send(terminal);
        Send(usual);
        Assert.Equal(usual.TakeInput(), terminal.TakeInput());
        // Nothing is left to return to.
        terminal.Write("\e[<u\e[?u");
        Assert.Equal("\e[?0u", terminal.TakeReplies());
    }

    /// <summary>The main screen has flags of its own, which wait there until the program leaves the other.</summary>
    [Fact]
    public void The_keys_of_the_screen_that_does_not_show_are_reset_too()
    {
        using var terminal = Create();
        terminal.Write("\e[>1u\e[?1049h");

        Reset(terminal);

        terminal.Emulator.Press(_interrupt);
        Assert.Equal("\u0003", terminal.TakeInput());
    }

    /// <summary>What a program prints after the reset looks as in a new terminal.</summary>
    [Theory]
    [InlineData("\e[2;4r")]
    [InlineData("\e[2;4r\e[?6h")]
    [InlineData("\e[?69h\e[3;8s")]
    [InlineData("\e(0")]
    [InlineData("\e)0\u000e")]
    [InlineData("\eN")]
    [InlineData("\e[4h")]
    [InlineData("\e[?7l")]
    [InlineData("\e[3g")]
    [InlineData("\e[1;4;31;42m")]
    [InlineData("\e]8;;https://example.com\a")]
    [InlineData("\e]4;1;#123456\a\e]10;#ff0000\a\e]11;#00ff00\a\e]12;#0000ff\a")]
    [InlineData("\e[?5h")]
    [InlineData("\e[?25l\e[5 q\e[?12h")]
    [InlineData("\e[?2026h")]
    [InlineData("\e]0;hidden")]
    [InlineData("\eP$q")]
    [InlineData("\e[12;")]
    [InlineData("\eP0;0q#1!200~")]
    [InlineData("\e7\e[2;4r\e(0\e[31m\e7")]
    [InlineData("\e[?1049h\e(0\e[31m\e[?6h\e[H")]
    [InlineData("\e[?47h")]
    public void Output_has_its_usual_effect(string output)
    {
        const string After =
            "\e[Hq\tq0123456789abcdefghij\e[31mr\e[m\e[5;1Hx\r\nz\e8\e[?1049hq\e[?1049l";
        using var usual = Create();
        using var terminal = Create();
        terminal.Write(output);

        Reset(terminal);
        Assert.False(terminal.Emulator.Updating);
        Assert.Equal(0, terminal.Emulator.HiddenBytes);
        terminal.Write(After);
        usual.Write(After);

        var (expected, actual) = (usual.Frame, terminal.Frame);
        Assert.Equal(expected.Cells.ToArray(), actual.Cells.ToArray());
        Assert.Equal(expected.Cursor, actual.Cursor);
        Assert.Equal(
            (expected.Foreground, expected.Background, expected.Modes, expected.ScrollbackRows),
            (actual.Foreground, actual.Background, actual.Modes, actual.ScrollbackRows)
        );
        Assert.Empty(actual.Links);
    }

    [Theory]
    [InlineData("\e[?1049h", 2, 1)]
    [InlineData("\e[?1048h\e[?1047h", 2, 1)]
    // No place was saved, so the cursor stays.
    [InlineData("\e[?47h", 3, 0)]
    public void The_main_screen_shows_with_the_cursor_it_had(string enter, int column, int row)
    {
        using var terminal = Create(columns: 6, rows: 2);
        terminal.Write($"1\r\n2\r\n$ {enter}\e[Hvi:");

        Reset(terminal);

        var frame = terminal.Frame;
        Assert.Equal("2|$", terminal.Screen());
        Assert.Equal(
            (1, column, row),
            (frame.ScrollbackRows, frame.Cursor.Column, frame.Cursor.Row)
        );
        Assert.Equal(TerminalModes.None, frame.Modes);
        Assert.Equal("|", terminal.Write("\e[?47h").Screen());
    }

    [Fact]
    public void A_selection_on_the_main_screen_and_the_colors_of_the_user_stay()
    {
        using var terminal = Create(columns: 10, rows: 1);
        var colors = TestTerminal.Colors with { Foreground = new Rgb(0x123456) };
        terminal.Emulator.SetColors(colors);
        terminal.Write("word\e]10;#ff0000\a");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);

        Reset(terminal);

        Assert.Equal("word", terminal.SelectedText());
        Assert.Equal(colors.Foreground, terminal.Cell(0, 0).Foreground);
    }

    private static void Send(TestTerminal terminal)
    {
        var emulator = terminal.Emulator;
        emulator.Press(_interrupt);
        emulator.Press(new TerminalKeyPress(TerminalKey.Enter, TerminalModifiers.Shift));
        emulator.Press(new TerminalKeyPress(TerminalKey.Up));
        emulator.Press(new TerminalKeyPress(TerminalKey.KeypadAdd));
        emulator.Paste("a");
        emulator.Focus(true);
        emulator.Send(new TerminalMouse(MouseAction.Press, MouseButton.Left, 1, 1));
        emulator.Send(new TerminalMouse(MouseAction.Move, MouseButton.None, 2, 1));
    }

    /// <summary>The host must not see it.</summary>
    private static void Reset(TestTerminal terminal)
    {
        terminal.TakeReplies();
        terminal.Emulator.Reset(keepsText: true);
        Assert.Equal("", terminal.TakeReplies() + terminal.TakeInput());
    }
}
