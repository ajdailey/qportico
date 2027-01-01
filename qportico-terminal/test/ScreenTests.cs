using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class ScreenTests : ContractTests
{
    [Fact]
    public void Text_wraps_at_the_last_column()
    {
        using var terminal = Create(columns: 5, rows: 3);

        terminal.Write("abcdefg\r\nh");

        Assert.Equal("abcde|fg|h", terminal.Screen());
        Assert.Equal((1, 2), (terminal.Frame.Cursor.Column, terminal.Frame.Cursor.Row));
    }

    [Fact]
    public void The_cursor_stays_on_the_last_column_while_a_wrap_is_pending()
    {
        using var terminal = Create(columns: 5, rows: 3);

        terminal.Write("abcde");

        Assert.Equal((4, 0), (terminal.Frame.Cursor.Column, terminal.Frame.Cursor.Row));
    }

    [Fact]
    public void A_wrapped_line_is_wrapped_again_for_a_new_width()
    {
        using var terminal = Create(columns: 10, rows: 4);
        terminal.Write("abcdefghijklmno\r\nnext\r\n");

        terminal.Emulator.Resize(new TerminalSize(5, 6));
        Assert.Equal("abcde|fghij|klmno|next||", terminal.Screen());

        terminal.Emulator.Resize(new TerminalSize(20, 6));
        Assert.Equal("abcdefghijklmno|next||||", terminal.Screen());
        Assert.Equal(new TerminalSize(20, 6), terminal.Emulator.Size);
    }

    [Fact]
    public void An_editor_on_the_second_screen_leaves_the_first_one_as_it_was()
    {
        using var terminal = Create(columns: 10, rows: 3);
        terminal.Write("$ vim\r\n");

        terminal.Write("\e[?1049h\e[?1h\e=\e[H\e[2J\e[1;3r~\e[2;1H~\e[3;1H\e[7mfile\e[m\e[1;1H");
        Assert.Equal("~|~|file", terminal.Screen());
        Assert.Equal(TerminalModes.AlternateScreen, terminal.Frame.Modes);
        Assert.Equal(0, terminal.Frame.ScrollbackRows);

        terminal.Write("\e[r\e[?1l\e>\e[?1049l");
        Assert.Equal("$ vim||", terminal.Screen());
        Assert.Equal(TerminalModes.None, terminal.Frame.Modes);
        Assert.Equal((0, 1), (terminal.Frame.Cursor.Column, terminal.Frame.Cursor.Row));
    }

    [Theory]
    [InlineData(20, 3)]
    [InlineData(20, 9)]
    [InlineData(10, 3)]
    [InlineData(40, 9)]
    public void The_cursor_returns_to_its_text_after_a_resize_on_the_second_screen(
        int columns,
        int rows
    )
    {
        using var terminal = Create(columns: 20, rows: 6);
        terminal.Write("1\r\n2\r\n3\r\n4\r\n5\r\n6\r\n7\r\n8\r\n$ \e[?1049h");

        terminal.Emulator.Resize(new TerminalSize(columns, rows));
        terminal.Write("\e[?1049lnext");

        var text = terminal.Screen().TrimEnd('|');
        Assert.EndsWith("7|8|$ next", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cursor_saved_at_the_end_of_a_row_is_valid_after_a_resize_on_the_second_screen()
    {
        using var terminal = Create(columns: 5, rows: 6);
        terminal.Write("1\r\n2\r\n3\r\n4\r\n5\r\nabcde\e[?1049h");

        terminal.Emulator.Resize(new TerminalSize(5, 2));
        terminal.Write("\e[?1049l\r\nx");

        Assert.Equal("abcde|x", terminal.Screen());
    }

    [Fact]
    public void A_wide_character_takes_two_cells()
    {
        using var terminal = Create(columns: 5, rows: 2);

        terminal.Write("a漢b");

        Assert.Equal(("漢", 2), (terminal.Cell(1, 0).Text, terminal.Cell(1, 0).Width));
        Assert.Equal((null, 0), (terminal.Cell(2, 0).Text, terminal.Cell(2, 0).Width));
        Assert.Equal("b", terminal.Cell(3, 0).Text);
    }

    [Fact]
    public void A_wide_character_that_does_not_fit_starts_the_next_row()
    {
        using var terminal = Create(columns: 5, rows: 2);

        terminal.Write("abcd漢");

        Assert.Equal("abcd|漢", terminal.Screen());
    }

    [Fact]
    public void Half_of_an_overwritten_wide_character_becomes_blank()
    {
        using var terminal = Create(columns: 5, rows: 1);

        terminal.Write("漢漢\e[1;2Hx\e[1;3Hy");

        Assert.Equal(" xy", terminal.Screen());
        Assert.All(terminal.Frame.Row(0).ToArray(), cell => Assert.Equal(1, cell.Width));
    }

    [Theory]
    [InlineData("e\u0301", 1)]
    [InlineData("\u0E01\u0E34\u0E49", 1)]
    [InlineData("\u0915\u0941", 1)]
    [InlineData("\U0001F600\u200D", 2)]
    public void Marks_join_the_character_before_them(string cluster, int width)
    {
        using var terminal = Create();

        terminal.Write($"{cluster}x");

        Assert.Equal((cluster, width), (terminal.Cell(0, 0).Text, terminal.Cell(0, 0).Width));
        Assert.Equal("x", terminal.Cell(width, 0).Text);
    }

    [Fact]
    public void An_emoji_sequence_takes_the_columns_a_remote_program_counts()
    {
        using var terminal = Create();

        terminal.Write("\U0001F468\u200D\U0001F469x\e[6n");

        Assert.Equal("\e[1;6R", terminal.TakeReplies());
    }

    [Fact]
    public void Line_drawing_characters_replace_letters()
    {
        using var terminal = Create(rows: 1);

        terminal.Write("\e(0lqk\e(Bq");

        Assert.Equal("┌─┐q", terminal.Screen());
    }

    [Theory]
    [InlineData("", CursorShape.Block)]
    [InlineData("\e[2 q", CursorShape.Block)]
    [InlineData("\e[4 q", CursorShape.Underline)]
    [InlineData("\e[6 q", CursorShape.Bar)]
    [InlineData("\e[5 q\ec", CursorShape.Block)]
    public void The_program_chooses_the_cursor_shape(string output, CursorShape shape)
    {
        using var terminal = Create();

        Assert.Equal(shape, terminal.Write(output).Frame.Cursor.Shape);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("\e[1 q", true)]
    [InlineData("\e[2 q", false)]
    [InlineData("\e[5 q", true)]
    [InlineData("\e[5 q\e[6 q", false)]
    [InlineData("\e[5 q\ec", false)]
    public void The_program_asks_for_a_blinking_cursor(string output, bool blinking)
    {
        using var terminal = Create();

        Assert.Equal(blinking, terminal.Write(output).Frame.Cursor.Blinking);
    }

    [Fact]
    public void The_program_hides_the_cursor()
    {
        using var terminal = Create();

        Assert.True(terminal.Frame.Cursor.Visible);
        Assert.False(terminal.Write("\e[?25l").Frame.Cursor.Visible);
        Assert.True(terminal.Write("\e[?25h").Frame.Cursor.Visible);
    }

    [Fact]
    public void A_full_reset_clears_the_screen_the_scrollback_and_the_colors()
    {
        using var terminal = Create(rows: 2);
        terminal.Write("1\r\n2\r\n3\e]11;#ffffff\a\e[?1049h\e[?1000h");

        terminal.Write("\ec");

        Assert.Equal("|", terminal.Screen());
        Assert.Equal(0, terminal.Frame.ScrollbackRows);
        Assert.Equal(TestTerminal.Colors.Background, terminal.Frame.Background);
        Assert.Equal(TerminalModes.None, terminal.Frame.Modes);
    }

    [Fact]
    public void A_frame_does_not_change_with_later_output()
    {
        using var terminal = Create(rows: 1);
        var frame = terminal.Write("one").Frame;

        terminal.Write("\rtwo");

        Assert.Equal("one", TestTerminal.Text(frame));
        Assert.Equal("two", terminal.Screen());
    }

    [Fact]
    public void The_bell_and_the_title_are_reported_once_per_write()
    {
        using var terminal = Create();

        terminal.Write("\a\a\a\e]2;one\a\e]0;two\e\\");

        Assert.Equal(1, terminal.Bells);
        Assert.Equal(["two"], terminal.Titles);
    }
}
