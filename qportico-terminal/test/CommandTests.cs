using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

/// <summary>What the user does to the whole terminal: clear, reset, word characters.</summary>
public sealed class CommandTests : ContractTests
{
    [Fact]
    public void Clearing_the_scrollback_keeps_the_screen()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write("1\r\n2\r\n3\r\n4");
        terminal.Emulator.ScrollTo(2);

        terminal.Emulator.ClearScrollback();

        var frame = terminal.Frame;
        Assert.Equal((0, 0), (frame.ScrollbackRows, frame.ScrollOffset));
        Assert.Equal("3|4", terminal.Screen());
        Assert.Equal((1, 1), (frame.Cursor.Column, frame.Cursor.Row));
        Assert.Equal("4x|5", terminal.Write("x\r\n5").Screen());
        Assert.Equal(1, terminal.Frame.ScrollbackRows);
    }

    [Fact]
    public void Clearing_the_scrollback_leaves_the_selected_text_of_the_screen()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write("1\r\n2\r\n3\r\n4");
        terminal.Emulator.SelectAll();

        terminal.Emulator.ClearScrollback();
        Assert.Equal("3\n4", terminal.SelectedText());

        terminal.Write("\r\n5\r\n6");
        terminal.Emulator.ClearScrollback();
        Assert.False(terminal.Frame.HasSelection);
    }

    [Fact]
    public void Clearing_on_the_second_screen_removes_the_rows_above_the_first_one()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write("1\r\n2\r\n3\r\n\e[?1049h\e[Hvi");

        terminal.Emulator.ClearScrollback();

        Assert.Equal("vi|", terminal.Screen());
        terminal.Write("\e[?1049l");
        Assert.Equal((0, "3|"), (terminal.Frame.ScrollbackRows, terminal.Screen()));
    }

    [Fact]
    public void A_line_does_not_go_on_from_a_row_that_was_cleared()
    {
        using var terminal = Create(columns: 4, rows: 1);
        terminal.Write("abcdef");
        terminal.Emulator.ClearScrollback();

        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Line);

        Assert.Equal("ef", terminal.SelectedText());
    }

    [Fact]
    public void A_reset_clears_everything_a_program_did()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write(
            "1\r\n2\r\n3\r\n\e[?1049h\e[?1000h\e[?2004h\e[?25l\e[5 q\e[1;31mvi\e[?2026h"
        );
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Line);

        terminal.Emulator.Reset();

        var frame = terminal.Frame;
        Assert.Equal("|", terminal.Screen());
        Assert.Equal(TerminalModes.None, frame.Modes);
        Assert.Equal(
            new TerminalCursor(0, 0, true, CursorShape.Block, TestTerminal.Colors.Cursor),
            frame.Cursor
        );
        Assert.Equal(
            (0, false, false),
            (frame.ScrollbackRows, frame.HasSelection, terminal.Emulator.Updating)
        );
        terminal.Write("x");
        Assert.Equal(TestTerminal.Colors.Foreground, terminal.Cell(0, 0).Foreground);
        Assert.Equal(TerminalStyle.None, terminal.Cell(0, 0).Style);
        Assert.Equal("", terminal.TakeReplies() + terminal.TakeInput());
    }

    [Theory]
    [InlineData("\e]0;hidden")]
    [InlineData("\e[12;")]
    [InlineData("\eP$q")]
    [InlineData("\e")]
    public void A_reset_ends_a_sequence_that_was_cut_off(string output)
    {
        using var terminal = Create();
        terminal.Write(output);

        terminal.Emulator.Reset();

        Assert.Equal(0, terminal.Emulator.HiddenBytes);
        Assert.Equal("m1", terminal.Write("m1").Screen().Split('|')[0]);
        Assert.Empty(terminal.Titles);
    }

    [Fact]
    public void A_reset_ends_a_character_that_was_cut_off()
    {
        using var terminal = Create();
        terminal.Write([0xE6, 0xBC]);

        terminal.Emulator.Reset();

        Assert.Equal("a", terminal.Write("a").Screen().Split('|')[0]);
    }

    [Fact]
    public void A_reset_keeps_what_the_user_set()
    {
        using var terminal = Create(columns: 10, rows: 1);
        var colors = TestTerminal.Colors with { Foreground = new Rgb(0x123456) };
        Assert.True(WordCharacters.TryCreate("$", out var words));
        terminal.Emulator.SetColors(colors);
        terminal.Emulator.SetWordCharacters(words);
        terminal.Write("\e]10;#ff0000\a");

        terminal.Emulator.Reset();
        terminal.Write("a$b/c");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);

        Assert.Equal(colors.Foreground, terminal.Cell(0, 0).Foreground);
        Assert.Equal("a$b", terminal.SelectedText());
    }

    [Fact]
    public void The_characters_of_a_word_can_be_chosen()
    {
        using var terminal = Create();
        terminal.Write("a.$b→\U0001F600c/d");
        Assert.True(WordCharacters.TryCreate("$→\U0001F600", out var words));

        terminal.Emulator.StartSelection(3, 0, SelectionUnit.Word);
        Assert.Equal("b", terminal.SelectedText());

        terminal.Emulator.SetWordCharacters(words);
        Assert.Equal("b", terminal.SelectedText());
        terminal.Emulator.StartSelection(3, 0, SelectionUnit.Word);
        Assert.Equal("$b→\U0001F600c", terminal.SelectedText());
    }

    [Fact]
    public void Without_other_characters_a_word_is_letters_and_digits()
    {
        using var terminal = Create();
        terminal.Write("ab1_c: d");
        Assert.True(WordCharacters.TryCreate("", out var words));

        terminal.Emulator.SetWordCharacters(words);
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);

        Assert.Equal("ab1", terminal.SelectedText());
    }
}
