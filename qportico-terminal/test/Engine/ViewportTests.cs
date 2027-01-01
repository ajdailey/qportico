namespace QPortico.Terminal.Tests.Engine;

/// <summary>The view on the scrollback, as the tests of the emulator's contract state it.</summary>
public sealed class ViewportTests
{
    private static string Numbers(int from, int to) =>
        string.Join("\r\n", Enumerable.Range(from, to - from + 1));

    private static TestScreen Scrolled(int offset, int last = 10, int scrollback = 100)
    {
        var screen = new TestScreen(20, 3, scrollback).Write(Numbers(1, last));
        screen.View.ScrollTo(offset);
        return screen;
    }

    [Theory]
    [InlineData(0, "8|9|10", 0)]
    [InlineData(2, "6|7|8", 2)]
    [InlineData(int.MaxValue, "1|2|3", 7)]
    [InlineData(int.MinValue, "8|9|10", 0)]
    public void The_view_scrolls_within_the_rows_there_are(int offset, string text, int expected)
    {
        var screen = Scrolled(offset);

        Assert.Equal((text, expected), (screen.ViewText, screen.View.Offset));
    }

    [Theory]
    [InlineData(1, 100)]
    [InlineData(5, 100)]
    [InlineData(1, 10)]
    [InlineData(5, 10)]
    public void It_stays_in_place_while_output_arrives(int offset, int scrollback)
    {
        var screen = Scrolled(offset, 50, scrollback);
        var view = screen.ViewText;

        screen.Write("\r\n" + Numbers(51, 54));

        Assert.Equal((view, offset + 4), (screen.ViewText, screen.View.Offset));
    }

    [Fact]
    public void It_shows_the_oldest_row_when_its_own_is_dropped()
    {
        var screen = Scrolled(5, 50, scrollback: 10).Write("\r\n" + Numbers(51, 100));

        Assert.Equal(("88|89|90", 10), (screen.ViewText, screen.View.Offset));
    }

    [Theory]
    [InlineData("\e[3J")]
    [InlineData("\ec")]
    [InlineData("\e[?47h\e[?47l")]
    [InlineData("\e[?47h")]
    public void It_is_live_again_after(string output)
    {
        var screen = Scrolled(2).Write(output + "\r\n" + Numbers(11, 20));

        Assert.Equal(("18|19|20", 0), (screen.ViewText, screen.View.Offset));
    }

    [Theory]
    [InlineData("\e[?47h", 1)]
    [InlineData("\e[?47h\e[?47h", 1)]
    [InlineData("\e[?47h\e[?47l", 2)]
    [InlineData("\e[?47h\ec", 2)]
    public void Changes_between_the_screens_are_counted(string output, int switches) =>
        Assert.Equal(switches, new TestScreen(10, 3).Write(output).Screen.Switches);

    [Fact]
    public void The_live_view_follows_the_output()
    {
        var screen = Scrolled(2);
        screen.View.ScrollTo(0);

        Assert.Equal("9|10|11", screen.Write("\r\n11").ViewText);
    }

    [Fact]
    public void The_alternate_screen_has_no_scrollback()
    {
        var screen = Scrolled(2).Write("\e[?1049h" + Numbers(1, 9));
        screen.View.ScrollTo(2);

        Assert.Equal(("7|8|9", 0), (screen.ViewText, screen.View.Offset));
    }

    [Theory]
    [InlineData(10, 3, "6|7|8")]
    [InlineData(20, 5, "4|5|6|7|8")]
    [InlineData(20, 2, "7|8")]
    [InlineData(3, 2, "7|8")]
    public void It_keeps_its_distance_when_the_size_changes(int columns, int lines, string text)
    {
        var screen = Scrolled(2).Resize(columns, lines);

        Assert.Equal((text, 2), (screen.ViewText, screen.View.Offset));
    }

    [Fact]
    public void A_terminal_without_scrollback_is_always_live()
    {
        var screen = Scrolled(5, scrollback: 0);

        Assert.Equal(("8|9|10", 0), (screen.ViewText, screen.View.Offset));
        Assert.Equal(("8|9|10|", 0), (screen.Resize(20, 4).ViewText, screen.View.Offset));
    }
}
