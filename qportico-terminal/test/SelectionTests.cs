using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class SelectionTests : ContractTests
{
    [Fact]
    public void A_click_selects_nothing()
    {
        using var terminal = Create();
        terminal.Write("text");

        terminal.Emulator.StartSelection(1, 0, SelectionUnit.Character);

        Assert.False(terminal.Frame.HasSelection);
        Assert.Equal("", terminal.SelectedText());
    }

    [Theory]
    [InlineData(1, 0, 2, 1)]
    [InlineData(2, 1, 1, 0)]
    public void Characters_are_selected_in_both_directions(int column, int row, int to, int toRow)
    {
        using var terminal = Create(columns: 5, rows: 2);
        terminal.Write("abc\r\ndefg");

        terminal.Emulator.StartSelection(column, row, SelectionUnit.Character);
        terminal.Emulator.ExtendSelection(to, toRow);

        Assert.Equal(".bc__|def..", terminal.Marked());
        Assert.Equal("bc\ndef", terminal.SelectedText());
        Assert.True(terminal.Frame.HasSelection);
    }

    [Theory]
    [InlineData(3, "/usr/local-1/a.txt")]
    [InlineData(0, "a")]
    [InlineData(1, "")]
    [InlineData(20, "|")]
    [InlineData(21, "Größe漢字")]
    [InlineData(27, "Größe漢字")]
    [InlineData(30, "(")]
    public void A_word_is_selected_whole(int column, string word)
    {
        using var terminal = Create(columns: 40, rows: 1);
        terminal.Write("a /usr/local-1/a.txt|Größe漢字(x)");

        terminal.Emulator.StartSelection(column, 0, SelectionUnit.Word);

        Assert.Equal(word, terminal.SelectedText());
    }

    /// <summary>Written spaces and cells nothing was written to are alike.</summary>
    [Theory]
    [InlineData("a  b", ".__.")]
    [InlineData("a\e[2Cb", ".__.")]
    [InlineData("a \e[Cb", ".__.")]
    public void The_blanks_between_words_are_selected_together(string output, string marked)
    {
        using var terminal = Create(columns: 4, rows: 1);
        terminal.Write(output);

        terminal.Emulator.StartSelection(1, 0, SelectionUnit.Word);

        Assert.Equal(marked, terminal.Marked());
    }

    [Theory]
    [InlineData("https://example.com x", 5, "https://example.com")]
    [InlineData("host:/path: x", 0, "host:/path")]
    [InlineData("host:/path: x", 4, "host:/path")]
    [InlineData("host:/path: x", 10, ":")]
    [InlineData("Error: x", 1, "Error")]
    [InlineData("Error: x", 5, ":")]
    [InlineData("Error:: x", 1, "Error")]
    [InlineData("Error:: x", 5, ":")]
    [InlineData("std::x", 3, "std::x")]
    [InlineData("字:", 1, "字")]
    [InlineData("::", 0, ":")]
    [InlineData("a:|b", 0, "a")]
    public void A_colon_belongs_to_a_word_unless_it_ends_it(string text, int column, string word)
    {
        using var terminal = Create(columns: 30, rows: 1);
        terminal.Write(text);

        terminal.Emulator.StartSelection(column, 0, SelectionUnit.Word);

        Assert.Equal(word, terminal.SelectedText());
    }

    [Theory]
    [InlineData("abcd:/x y", "abcd:/x")]
    [InlineData("abcde: y", "abcde")]
    [InlineData("abcd:: y", "abcd")]
    public void A_colon_at_the_edge_of_a_wrapped_row_is_treated_the_same(string text, string word)
    {
        using var terminal = Create(columns: 5, rows: 3);
        terminal.Write(text);

        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);

        Assert.Equal(word, terminal.SelectedText());
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    public void A_word_continues_on_a_wrapped_row(int column, int row)
    {
        using var terminal = Create(columns: 5, rows: 3);
        terminal.Write("abcdefg hi\r\nx");

        terminal.Emulator.StartSelection(column, row, SelectionUnit.Word);

        Assert.Equal("abcde|fg...|.....", terminal.Marked());
        Assert.Equal("abcdefg", terminal.SelectedText());
    }

    [Theory]
    [InlineData(5, 9, "two three")]
    [InlineData(5, 1, "one two")]
    [InlineData(5, 6, "two")]
    public void A_word_selection_grows_by_words_and_keeps_the_first(int from, int to, string text)
    {
        using var terminal = Create(columns: 20, rows: 1);
        terminal.Write("one two three four");

        terminal.Emulator.StartSelection(from, 0, SelectionUnit.Word);
        terminal.Emulator.ExtendSelection(to, 0);

        Assert.Equal(text, terminal.SelectedText());
    }

    [Fact]
    public void A_line_is_selected_with_its_wrapped_rows()
    {
        using var terminal = Create(columns: 5, rows: 4);
        terminal.Write("one\r\nabcdefg\r\nend");

        terminal.Emulator.StartSelection(1, 2, SelectionUnit.Line);
        Assert.Equal(".....|abcde|fg___|.....", terminal.Marked());
        Assert.Equal("abcdefg", terminal.SelectedText());

        terminal.Emulator.ExtendSelection(0, 0);
        Assert.Equal("one\nabcdefg", terminal.SelectedText());

        terminal.Emulator.ExtendSelection(0, 3);
        Assert.Equal("abcdefg\nend", terminal.SelectedText());
    }

    [Fact]
    public void Blanks_at_the_end_of_a_line_are_left_out_and_inside_a_wrapped_line_kept()
    {
        using var terminal = Create(columns: 5, rows: 3);
        terminal.Write("abc  de  \r\n x   ");

        terminal.Emulator.SelectAll();

        Assert.Equal("abc  de\n x", terminal.SelectedText());
    }

    [Fact]
    public void The_gap_before_a_wrapped_wide_character_is_left_out()
    {
        using var terminal = Create(columns: 5, rows: 2);
        terminal.Write("abcd漢字");

        terminal.Emulator.SelectAll();

        Assert.Equal("abcd漢字", terminal.SelectedText());
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void Half_of_a_wide_character_selects_all_of_it(int from, int to)
    {
        using var terminal = Create(columns: 5, rows: 1);
        terminal.Write("a漢b");

        terminal.Emulator.StartSelection(from, 0, SelectionUnit.Character);
        terminal.Emulator.ExtendSelection(to, 0);

        Assert.Equal("漢", terminal.SelectedText());
        Assert.True(terminal.Cell(1, 0).Selected && terminal.Cell(2, 0).Selected);
        Assert.False(terminal.Cell(3, 0).Selected);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(4)]
    public void A_selection_stays_on_its_text_while_output_scrolls(int scrollback)
    {
        using var terminal = Create(columns: 8, rows: 3, scrollback);
        terminal.Write("1\r\n2\r\n3\r\n4\r\n5\r\n6\r\nseven\r\neight\r\nnine");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);
        terminal.Emulator.ExtendSelection(0, 1);

        terminal.Write("\r\n10\r\n11");

        Assert.Equal("seven\neight", terminal.SelectedText());
        Assert.Equal("........|........|........", terminal.Marked());
        terminal.Emulator.ScrollTo(2);
        Assert.Equal("seven___|eight...|........", terminal.Marked());
    }

    [Fact]
    public void A_selection_shrinks_and_ends_when_the_scrollback_drops_its_rows()
    {
        using var terminal = Create(columns: 8, rows: 2, scrollback: 2);
        terminal.Write("1\r\n2\r\n3\r\n4");
        terminal.Emulator.SelectAll();
        Assert.Equal("1\n2\n3\n4", terminal.SelectedText());

        terminal.Write("\r\n5\r\n6");
        Assert.Equal("3\n4", terminal.SelectedText());

        terminal.Write("\r\n7\r\n8");
        Assert.Equal("", terminal.SelectedText());
        Assert.False(terminal.Frame.HasSelection);
    }

    [Fact]
    public void Text_on_the_second_screen_is_selected_until_the_screen_changes()
    {
        using var terminal = Create(columns: 8, rows: 2);
        terminal.Write("1\r\n2\r\n3\r\n\e[?1049h\e[Hsecond");

        terminal.Emulator.StartSelection(2, 0, SelectionUnit.Word);
        Assert.Equal("second", terminal.SelectedText());
        terminal.Write("\e[2;1Hmore");
        Assert.Equal("second", terminal.SelectedText());

        terminal.Write("\e[?1049l");
        Assert.False(terminal.Frame.HasSelection);
    }

    [Theory]
    [InlineData("\u0939\u093F\u0928\u094D\u0926\u0940 x", 0)]
    [InlineData("\u0939\u093F\u0928\u094D\u0926\u0940 x", 1)]
    public void The_vowel_signs_of_a_word_belong_to_it(string text, int column)
    {
        using var terminal = Create();
        terminal.Write(text);

        terminal.Emulator.StartSelection(column, 0, SelectionUnit.Word);

        Assert.Equal(text[..^2], terminal.SelectedText());
    }

    [Fact]
    public void A_word_goes_on_past_the_gap_before_a_wide_character()
    {
        using var terminal = Create(columns: 5, rows: 2);
        terminal.Write("abcd漢字");

        terminal.Emulator.StartSelection(3, 1, SelectionUnit.Word);

        Assert.Equal("abcd漢字", terminal.SelectedText());
    }

    /// <summary>
    /// Text from before in the cell that a wide character leaves free would show, and show as
    /// selected, but be in no copy.
    /// </summary>
    [Theory]
    [InlineData("vwxyz\rabcd漢字")]
    [InlineData("vwx漢\rabcd漢字")]
    [InlineData("vwxyz\rabcd\e[4h漢字")]
    public void Old_text_in_the_gap_is_blanked(string output)
    {
        using var terminal = Create(columns: 5, rows: 2);
        terminal.Write(output);

        terminal.Emulator.SelectAll();

        Assert.Equal("abcd|漢字", terminal.Screen());
        Assert.Equal("abcd漢字", terminal.SelectedText());
        terminal.Emulator.StartSelection(2, 0, SelectionUnit.Character);
        terminal.Emulator.ExtendSelection(4, 0);
        Assert.Equal("cd", terminal.SelectedText());
    }

    [Fact]
    public void The_gap_takes_the_background_of_the_pen()
    {
        using var terminal = Create(columns: 5, rows: 2);

        terminal.Write("vwxyz\rabcd\e[48;2;1;2;3m漢");

        Assert.Equal(new Rgb(0x010203), terminal.Cell(4, 0).Background);
    }

    [Theory]
    [InlineData(1, 0, 3, 2)]
    [InlineData(3, 2, 1, 0)]
    [InlineData(3, 0, 1, 2)]
    [InlineData(1, 2, 3, 0)]
    public void A_rectangle_is_selected_from_any_corner(int column, int row, int to, int toRow)
    {
        using var terminal = Create(columns: 6, rows: 4);
        terminal.Write("abcdef\r\ng\r\nhij\r\nk");

        terminal.Emulator.StartSelection(column, row, SelectionUnit.Rectangle);
        Assert.False(terminal.Frame.HasSelection);
        terminal.Emulator.ExtendSelection(to, toRow);

        Assert.Equal(".bcd..|.___..|.ij_..|......", terminal.Marked());
        Assert.Equal("bcd\n\nij", terminal.SelectedText());
    }

    [Fact]
    public void A_rectangle_does_not_join_wrapped_rows()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write("abcdefgh");

        terminal.Emulator.StartSelection(2, 0, SelectionUnit.Rectangle);
        terminal.Emulator.ExtendSelection(3, 1);

        Assert.Equal("cd\ngh", terminal.SelectedText());
    }

    [Fact]
    public void A_rectangle_takes_wide_characters_whole()
    {
        using var terminal = Create(columns: 6, rows: 3);
        terminal.Write("漢漢漢\r\na漢字b\r\nabcdef");

        terminal.Emulator.StartSelection(1, 0, SelectionUnit.Rectangle);
        terminal.Emulator.ExtendSelection(2, 2);

        Assert.Equal("漢_漢_..|.漢_...|.bc...", terminal.Marked());
        Assert.Equal("漢漢\n漢\nbc", terminal.SelectedText());
    }

    [Fact]
    public void A_rectangle_keeps_its_columns_when_the_scrollback_drops_rows()
    {
        using var terminal = Create(columns: 6, rows: 2, scrollback: 1);
        terminal.Write("abc\r\ndef\r\nghi");
        terminal.Emulator.ScrollTo(1);
        terminal.Emulator.StartSelection(1, 0, SelectionUnit.Rectangle);
        terminal.Emulator.ExtendSelection(2, 1);
        Assert.Equal("bc\nef", terminal.SelectedText());

        terminal.Write("\r\njkl");
        Assert.Equal("ef", terminal.SelectedText());
    }

    [Fact]
    public void A_new_width_removes_the_selection_and_a_new_height_keeps_it()
    {
        using var terminal = Create(columns: 8, rows: 3);
        terminal.Write("1\r\n2\r\nword");
        terminal.Emulator.StartSelection(0, 2, SelectionUnit.Word);

        terminal.Emulator.Resize(new TerminalSize(8, 2));
        Assert.Equal("word", terminal.SelectedText());

        terminal.Emulator.Resize(new TerminalSize(9, 2));
        Assert.False(terminal.Frame.HasSelection);
    }

    [Fact]
    public void Clearing_removes_the_selection_and_its_start()
    {
        using var terminal = Create();
        terminal.Write("text");
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);

        terminal.Emulator.ClearSelection();
        terminal.Emulator.ExtendSelection(3, 0);

        Assert.False(terminal.Frame.HasSelection);
    }

    [Fact]
    public void Positions_outside_the_screen_are_moved_to_its_edge()
    {
        using var terminal = Create(columns: 4, rows: 2);
        terminal.Write("abcdefgh");

        terminal.Emulator.StartSelection(-5, -5, SelectionUnit.Character);
        terminal.Emulator.ExtendSelection(500, 500);

        Assert.Equal("abcdefgh", terminal.SelectedText());
    }

    [Fact]
    public void Selecting_an_empty_terminal_selects_nothing()
    {
        using var terminal = Create();

        terminal.Emulator.SelectAll();

        Assert.False(terminal.Frame.HasSelection);
    }
}
