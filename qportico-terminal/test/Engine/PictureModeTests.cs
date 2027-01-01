namespace QPortico.Terminal.Tests.Engine;

/// <summary>The modes <c>?80</c> and <c>?8452</c>, measured in xterm 398 except where a test says so.</summary>
public sealed class PictureModeTests
{
    private static string Picture(int columns, int rows) => PictureCheck.Filled(columns, rows);

    /// <summary>The start is the top left of the screen, and nothing else moves.</summary>
    [Theory]
    [InlineData("\e[3;5H", 3, 5)]
    [InlineData("\e[2;4r\e[4;5H", 4, 5)]
    [InlineData("\e[2;4r\e[?6h\e[2;5H", 2, 5)]
    [InlineData("\e[?69h\e[4;9s\e[3;5H", 3, 5)]
    [InlineData("\e[?8452h\e[3;5H", 3, 5)]
    public void Mode_80_starts_at_the_top_left(string start, int line, int column)
    {
        var screen = new TestScreen().Write($"\e[?80h{start}{Picture(3, 2)}");

        Assert.Equal("0:0-2=1[0,0] 1:0-2=1[0,1]", screen.Places);
        Assert.Equal((line, column), screen.Cursor);
        screen.Check();
    }

    /// <summary>The width is that of the screen, wherever the cursor and the margins are.</summary>
    [Fact]
    public void Mode_80_cuts_at_the_edges_and_does_not_scroll()
    {
        var screen = new TestScreen(6, 3).Write(
            $"a\r\nb\r\nc\e[?69h\e[2;3s\e[3;6H\e[?80h{Picture(9, 5)}"
        );

        Assert.Equal("0:0-5=1[0,0] 1:0-5=1[0,1] 2:0-5=1[0,2]", screen.Places);
        Assert.Equal((3, 6), screen.Cursor);
        Assert.Empty(screen.Kept);
        screen.Check();
    }

    [Fact]
    public void Mode_80_leaves_a_pending_wrap_and_ends_with_the_mode()
    {
        var screen = new TestScreen(4, 3).Write($"\e[?80habcd{Picture(1, 1)}e");
        Assert.Equal((" bcd|e|", "0:0-0=1[0,0]"), (screen.Text, screen.Places));

        screen.Write($"\e[?80l{Picture(1, 1)}");
        Assert.Equal("0:0-0=1[0,0] 1:1-1=2[0,0]", screen.Places);
    }

    [Theory]
    [InlineData("\e[2;3H", 3, 2, 3, 6)]
    // The picture ends in the last column, or is cut there.
    [InlineData("\e[2;18H", 3, 2, 3, 20)]
    [InlineData("\e[2;18H", 9, 1, 2, 20)]
    [InlineData("\e[2;17H", 3, 1, 2, 20)]
    // It scrolls as without the mode.
    [InlineData("\e[5;1H", 2, 3, 5, 3)]
    [InlineData("\e[?69h\e[3;9s\e[2;4H", 20, 1, 2, 9)]
    public void Mode_8452_puts_the_cursor_after_the_picture(
        string start,
        int columns,
        int rows,
        int line,
        int column
    )
    {
        var screen = new TestScreen().Write($"\e[?8452h{start}{Picture(columns, rows)}");

        Assert.Equal((line, column), screen.Cursor);
        screen.Check();
    }

    [Fact]
    public void After_a_picture_up_to_the_last_column_a_wrap_is_pending()
    {
        var screen = new TestScreen(6, 3).Write($"\e[?8452h\e[1;4H{Picture(3, 1)}x");
        Assert.Equal(("|x|", "0:3-5=1[0,0]"), (screen.Text, screen.Places));

        // One column is free, so none is.
        screen.Write($"\e[2J\e[1;3H{Picture(3, 1)}x");
        Assert.Equal("     x||", screen.Text);

        // The wrap that was pending ends, as the cursor moves to the picture's end.
        screen.Write($"\e[2J\e[1;1Habcdef\e[1;1H{Picture(1, 1)}x");
        Assert.Equal(" xcdef||", screen.Text);
    }

    [Fact]
    public void A_mode_of_another_kind_does_not_change_the_place()
    {
        var screen = new TestScreen().Write($"\e[?1070l\e[80h\e[8452h\e[2;3H{Picture(2, 1)}");

        Assert.Equal("1:2-3=1[0,0]", screen.Places);
        Assert.Equal((2, 3), screen.Cursor);
    }
}
