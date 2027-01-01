using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class ScrollbackTests : ContractTests
{
    private static string Numbers(int from, int to) =>
        string.Join("\r\n", Enumerable.Range(from, to - from + 1));

    [Fact]
    public void The_view_scrolls_within_the_rows_there_are()
    {
        using var terminal = Create(rows: 3);
        terminal.Write(Numbers(1, 10));
        Assert.Equal((7, 0), (terminal.Frame.ScrollbackRows, terminal.Frame.ScrollOffset));

        terminal.Emulator.ScrollTo(2);
        Assert.Equal("6|7|8", terminal.Screen());
        Assert.Equal(2, terminal.Frame.ScrollOffset);

        terminal.Emulator.ScrollTo(int.MaxValue);
        Assert.Equal("1|2|3", terminal.Screen());

        terminal.Emulator.ScrollTo(int.MinValue);
        Assert.Equal("8|9|10", terminal.Screen());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void A_scrolled_view_stays_in_place_while_output_arrives(int offset)
    {
        using var terminal = Create(rows: 3, scrollback: 100);
        terminal.Write(Numbers(1, 10));
        terminal.Emulator.ScrollTo(offset);
        var view = terminal.Screen();

        terminal.Write("\r\n" + Numbers(11, 20));

        Assert.Equal(view, terminal.Screen());
        Assert.Equal(offset + 10, terminal.Frame.ScrollOffset);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void A_scrolled_view_stays_in_place_while_a_full_scrollback_drops_rows(int offset)
    {
        using var terminal = Create(rows: 3, scrollback: 10);
        terminal.Write(Numbers(1, 50));
        terminal.Emulator.ScrollTo(offset);
        var view = terminal.Screen();

        terminal.Write("\r\n" + Numbers(51, 54));

        Assert.Equal(view, terminal.Screen());
        Assert.Equal(offset + 4, terminal.Frame.ScrollOffset);
    }

    [Fact]
    public void A_scrolled_view_shows_the_oldest_row_when_its_own_is_dropped()
    {
        using var terminal = Create(rows: 3, scrollback: 10);
        terminal.Write(Numbers(1, 50));
        terminal.Emulator.ScrollTo(5);

        terminal.Write("\r\n" + Numbers(51, 100));

        Assert.Equal("88|89|90", terminal.Screen());
        Assert.Equal(10, terminal.Frame.ScrollOffset);
    }

    [Fact]
    public void The_live_view_follows_the_output()
    {
        using var terminal = Create(rows: 3);
        terminal.Write(Numbers(1, 10));
        terminal.Emulator.ScrollTo(2);
        terminal.Emulator.ScrollTo(0);

        terminal.Write("\r\n11");

        Assert.Equal("9|10|11", terminal.Screen());
    }

    [Fact]
    public void Clearing_the_scrollback_returns_to_the_live_screen()
    {
        using var terminal = Create(rows: 3);
        terminal.Write(Numbers(1, 10));
        terminal.Emulator.ScrollTo(2);

        terminal.Write("\e[3J\r\n" + Numbers(11, 20));

        Assert.Equal("18|19|20", terminal.Screen());
        Assert.Equal(0, terminal.Frame.ScrollOffset);
    }

    [Fact]
    public void The_cursor_is_hidden_while_it_is_outside_the_view()
    {
        using var terminal = Create(rows: 3);
        terminal.Write(Numbers(1, 10) + "\e[1;1H");

        terminal.Emulator.ScrollTo(2);
        Assert.True(terminal.Frame.Cursor.Visible);
        Assert.Equal(2, terminal.Frame.Cursor.Row);

        terminal.Emulator.ScrollTo(3);
        Assert.False(terminal.Frame.Cursor.Visible);
    }

    [Fact]
    public void Typing_and_pasting_show_the_live_screen()
    {
        using var terminal = Create(rows: 3);
        terminal.Write(Numbers(1, 10));

        terminal.Emulator.ScrollTo(2);
        Assert.True(terminal.Emulator.Press(new TerminalKeyPress(TerminalKey.Up)));
        Assert.Equal(0, terminal.Frame.ScrollOffset);

        terminal.Emulator.ScrollTo(2);
        terminal.Emulator.Type("x");
        Assert.Equal(0, terminal.Frame.ScrollOffset);

        terminal.Emulator.ScrollTo(2);
        terminal.Emulator.Paste("x");
        Assert.Equal(0, terminal.Frame.ScrollOffset);
    }

    [Fact]
    public void The_second_screen_starts_live_and_has_no_scrollback()
    {
        using var terminal = Create(rows: 3);
        terminal.Write(Numbers(1, 10));
        terminal.Emulator.ScrollTo(2);

        terminal.Write("\e[?1049h" + Numbers(1, 9));
        terminal.Emulator.ScrollTo(2);

        Assert.Equal("7|8|9", terminal.Screen());
        Assert.Equal((0, 0), (terminal.Frame.ScrollbackRows, terminal.Frame.ScrollOffset));
    }

    [Fact]
    public void A_scrolled_view_keeps_its_distance_when_the_size_changes()
    {
        using var terminal = Create(columns: 20, rows: 3);
        terminal.Write(Numbers(1, 10));
        terminal.Emulator.ScrollTo(2);

        terminal.Emulator.Resize(new TerminalSize(10, 3));

        Assert.Equal("6|7|8", terminal.Screen());
        Assert.Equal(2, terminal.Frame.ScrollOffset);
    }

    [Fact]
    public void A_terminal_without_scrollback_works()
    {
        using var terminal = Create(rows: 3, scrollback: 0);

        terminal.Write(Numbers(1, 10));
        terminal.Emulator.ScrollTo(5);

        Assert.Equal("8|9|10", terminal.Screen());
        Assert.Equal(0, terminal.Frame.ScrollbackRows);
    }
}
