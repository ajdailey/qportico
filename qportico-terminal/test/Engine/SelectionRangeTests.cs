using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Limits of a selection and what changes under it.</summary>
public sealed class SelectionRangeTests
{
    private static TestTerminal Create(int columns = 20, int rows = 5, int scrollback = 100) =>
        new(columns, rows, scrollback);

    /// <summary>
    /// A program can print a word or colons without end, and each move of the pointer searches
    /// again.
    /// </summary>
    [Theory]
    [InlineData('x', 2 * WordFinder.Longest + 1)]
    [InlineData(' ', 0)]
    [InlineData(':', 1)]
    public void A_word_has_a_longest_length(char character, int length)
    {
        using var terminal = Create(columns: 1000, rows: 10, scrollback: 1000);
        terminal.Write(new string(character, 400_000));
        terminal.Emulator.ScrollTo(200);

        terminal.Emulator.StartSelection(500, 5, SelectionUnit.Word);

        Assert.Equal(length, terminal.SelectedText().Length);
    }

    [Fact]
    public void A_line_can_fill_the_scrollback()
    {
        using var terminal = Create(columns: 10, rows: 5, scrollback: 1000);
        terminal.Write(new string('x', 100_000));

        terminal.Emulator.StartSelection(0, 2, SelectionUnit.Line);

        Assert.Equal(10_050, terminal.SelectedText().Length);
    }

    [Theory]
    [InlineData("\ec")]
    [InlineData("\e[?47h\e[?47l")]
    [InlineData("\e[?1049h")]
    public void It_ends_with_the_screen(string output)
    {
        using var terminal = Create();
        terminal.Write("text");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);

        terminal.Write(output + "\e[Hmore");
        terminal.Emulator.ExtendSelection(2, 0);

        Assert.False(terminal.Frame.HasSelection);
        Assert.Equal("", terminal.SelectedText());
    }

    [Fact]
    public void Clearing_the_scrollback_leaves_what_is_selected_on_the_screen()
    {
        using var terminal = Create(rows: 2);
        terminal.Write("1\r\n2\r\n3\r\n4");
        terminal.Emulator.SelectAll();

        terminal.Write("\e[3J");

        Assert.Equal("3\n4", terminal.SelectedText());
    }

    /// <summary>Rows that a smaller screen cut off are gone; later ones get their numbers.</summary>
    [Fact]
    public void Rows_cut_from_the_end_leave_the_selection()
    {
        using var terminal = Create(rows: 4);
        terminal.Write("1\r\n2\r\n3\r\nfour\e[H");
        terminal.Emulator.StartSelection(0, 3, SelectionUnit.Word);
        terminal.Emulator.Resize(new TerminalSize(20, 2));

        terminal.Emulator.Resize(new TerminalSize(20, 4));
        terminal.Write("\e[4;1Hnew");

        Assert.False(terminal.Frame.HasSelection);
    }

    [Fact]
    public void Rows_cut_from_the_end_leave_the_marks_but_not_the_copy()
    {
        using var terminal = Create(rows: 4);
        terminal.Write("1\r\ntwo\r\n3\r\nfour\e[H");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Character);
        terminal.Emulator.ExtendSelection(1, 3);

        terminal.Emulator.Resize(new TerminalSize(20, 2));

        Assert.Equal("1\ntwo\n3\nfo", terminal.SelectedText());
        Assert.True(terminal.Frame.SelectionChanged);
        Assert.Equal(2 * 20, terminal.Frame.Cells.ToArray().Count(cell => cell.Selected));
    }

    /// <summary>
    /// The end of a selection can come to lie inside another wide character, which is then selected
    /// whole. The copy has what was selected.
    /// </summary>
    [Fact]
    public void Text_that_changes_under_a_selection_is_never_cut()
    {
        using var terminal = Create(columns: 6, rows: 1);
        terminal.Write("abcdef");
        terminal.Emulator.StartSelection(1, 0, SelectionUnit.Character);
        terminal.Emulator.ExtendSelection(2, 0);

        terminal.Write("\r漢字漢");

        Assert.Equal("漢_字_..", terminal.Marked());
        Assert.Equal("bc", terminal.SelectedText());
    }

    [Fact]
    public void Hidden_characters_are_copied_as_blanks_of_their_width()
    {
        using var terminal = Create();
        terminal.Write("a\e[8m漢:x\e[mb");

        terminal.Emulator.SelectAll();
        Assert.Equal("a    b", terminal.SelectedText());

        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);
        Assert.Equal("a", terminal.SelectedText());
        terminal.Emulator.StartSelection(3, 0, SelectionUnit.Word);
        Assert.Equal(".____.", terminal.Marked()[..6]);
    }

    [Fact]
    public void A_click_after_selecting_all_starts_again()
    {
        using var terminal = Create();
        terminal.Write("one two");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Rectangle);
        terminal.Emulator.SelectAll();
        Assert.Equal("one two", terminal.SelectedText());

        terminal.Emulator.ExtendSelection(1, 0);
        Assert.Equal("one two", terminal.SelectedText());

        terminal.Emulator.StartSelection(4, 0, SelectionUnit.Character);
        Assert.False(terminal.Frame.HasSelection);
    }

    [Fact]
    public void Selecting_all_replaces_a_rectangle_and_outlasts_an_earlier_screen_change()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write("\e[?47h\e[?47labcdefgh");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Rectangle);
        terminal.Emulator.ClearSelection();
        terminal.Write("\e[?47h\e[?47l");

        terminal.Emulator.SelectAll();
        terminal.Write("\a");

        Assert.Equal("abcdefgh", terminal.SelectedText());
    }

    /// <summary>The text is put together in parts, none of which cuts a character.</summary>
    [Theory]
    [InlineData("x")]
    [InlineData("\U0001F600")]
    [InlineData("e\u0301\u0302\u0303\u0304\u0305\u0306\u0307\u0308")]
    [InlineData("\U0001F600\U0001E8D0\U0001E8D1\U0001E8D2\U0001E8D3\U0001E8D4\U0001E8D5\U0001E8D6")]
    public void A_long_row_is_copied_whole(string character)
    {
        using var terminal = Create(columns: 1000, rows: 1);
        var text = string.Concat(Enumerable.Repeat(character, 400));
        terminal.Write(text);

        terminal.Emulator.SelectAll();

        Assert.Equal(text, terminal.SelectedText());
    }
}
