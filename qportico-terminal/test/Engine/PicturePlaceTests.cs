using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Where a picture lands and what later output does to it. Most cases were measured in xterm 398 with a
/// cell of 6 by 13 pixels on a screen of 80 by 24.
/// </summary>
public sealed class PicturePlaceTests
{
    /// <summary>4 by 2 cells.</summary>
    private const string Picture = "\eP0;1q\"1;1;24;26#1!24~-!24~-!24~-!24~-!24B\e\\";

    /// <summary><see cref="Picture"/> in the third row and the fifth column.</summary>
    private const string Placed = "\e[3;5H" + Picture;

    private static TestScreen Screen(int columns = 80, int lines = 24)
    {
        var screen = new TestScreen(columns, lines);
        screen.Interpreter.Pictures.Cell = new CellPixels(6, 13);
        return screen;
    }

    private static string Bands(int count, int columns = 20) =>
        "\eP0;1q#1" + string.Join('-', Enumerable.Repeat($"!{columns}~", count)) + "\e\\";

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    public void The_cursor_ends_in_the_last_row_and_the_first_column(int bands, int rows)
    {
        var screen = Screen().Write($"\e[3;5Hab{Bands(bands)}");

        Assert.Equal((2 + rows, 7), screen.Cursor);
        var expected = Enumerable.Range(0, rows).Select(row => $"{row + 2}:6-9=1[0,{row}]");
        Assert.Equal(string.Join(' ', expected), screen.Places);
        Assert.Equal("ab", screen.Text.Split('|')[2].Trim());
        screen.Check();
    }

    [Theory]
    [InlineData("ab\eP0;1q\e\\", 1, 3)]
    [InlineData("ab\ePq\"1;1;20;30\e\\", 1, 3)]
    [InlineData("ab\ePq\"1;1;20;30~\u0018", 1, 3)]
    [InlineData("ab\ePq\"1;1;20;30~\e[m", 1, 3)]
    public void Without_a_picture_the_cursor_stays(string output, int line, int column)
    {
        var screen = Screen().Write(output);

        Assert.Equal((line, column), screen.Cursor);
        Assert.Equal(("", 0, 0), (screen.Places, screen.Pictures.Count, screen.Pictures.Bytes));
    }

    /// <summary>The size without a painted pixel moves the cursor, and nothing is kept.</summary>
    [Fact]
    public void A_transparent_picture_takes_room_and_no_memory()
    {
        var screen = Screen().Write("abc\r\eP;1q\"1;1;20;30?\e\\");

        Assert.Equal((3, 1), screen.Cursor);
        Assert.Equal("abc", screen.Text.Split('|')[0]);
        Assert.Equal((0, 0L), (screen.Pictures.Count, screen.Pictures.Bytes));
    }

    /// <summary>The rows go to the scrollback as those of text do.</summary>
    [Fact]
    public void At_the_last_row_the_screen_scrolls()
    {
        var screen = Screen().Write($"top\e[24;3Hz{Bands(5)}");

        Assert.Equal((24, 4), screen.Cursor);
        Assert.Equal("21:3-6=1[0,0] 22:3-6=1[0,1] 23:3-6=1[0,2]", screen.Places);
        Assert.Equal(["top", ""], screen.Kept);
        screen.Check();
    }

    [Fact]
    public void A_picture_higher_than_the_screen_goes_on_in_the_scrollback()
    {
        var screen = Screen(20, 4).Write($"a\r\nb\r\n{Bands(20)}");

        // 120 pixels are 10 rows of cells.
        Assert.Equal(
            ["a", "b", .. Enumerable.Range(0, 6).Select(row => $"0-3=1[0,{row}]")],
            screen.Kept
        );
        Assert.Equal("0:0-3=1[0,6] 1:0-3=1[0,7] 2:0-3=1[0,8] 3:0-3=1[0,9]", screen.Places);
        Assert.Equal((4, 1), screen.Cursor);
        screen.Check();
    }

    [Theory]
    // xterm scrolls one row more and leaves the last row of the region blank.
    [InlineData(
        "\e[5;10r\e[9;3Hz",
        10,
        4,
        "5:3-6=1[0,0] 6:3-6=1[0,1] 7:3-6=1[0,2] 8:3-6=1[0,3] 9:3-6=1[0,4]"
    )]
    [InlineData("\e[5;6r\e[6;3Hz", 6, 4, "4:3-6=1[0,3] 5:3-6=1[0,4]")]
    // Below the region a line feed does not scroll. xterm goes into the region.
    [InlineData("\e[5;10r\e[23;3Hz", 24, 4, "22:3-6=1[0,0] 23:3-6=1[0,1]")]
    [InlineData(
        "\e[5;10r\e[?6h\e[2;3H",
        6,
        3,
        "5:2-5=1[0,0] 6:2-5=1[0,1] 7:2-5=1[0,2] 8:2-5=1[0,3] 9:2-5=1[0,4]"
    )]
    // At the bottom margin, but beside the region.
    [InlineData("\e[?69h\e[10;20s\e[24;3H", 24, 3, "23:2-5=1[0,0]")]
    [InlineData(
        "\e[?69h\e[10;20s\e[23;12H",
        24,
        12,
        "19:11-14=1[0,0] 20:11-14=1[0,1] 21:11-14=1[0,2] 22:11-14=1[0,3] 23:11-14=1[0,4]"
    )]
    // Only two columns of the picture fit. Its first rows scroll out of the region, which has no scrollback.
    [InlineData("\e[?69h\e[10;13s\e[23;24r\e[23;12H", 24, 12, "22:11-12=1[0,3] 23:11-12=1[0,4]")]
    public void Inside_margins_the_region_scrolls(string start, int line, int column, string places)
    {
        var screen = Screen().Write(start + Bands(10));

        Assert.Equal(places, screen.Places);
        Assert.Empty(screen.Kept);
        Assert.Equal((line, column), screen.Cursor);
        screen.Check();
    }

    [Theory]
    [InlineData("\e[3;78H", 3, "2:77-79=1[0,0]", 3, 79)]
    // The wrap stays pending, so the next character does not replace the picture.
    [InlineData("\e[3;79Hab", 3, "2:79-79=1[0,0]", 4, 2)]
    [InlineData("\e[?69h\e[10;20s\e[3;12Hz", 3, "2:12-19=1[0,0]", 3, 14)]
    // Right of the region the picture reaches the edge of the screen, left of it the right margin.
    [InlineData("\e[?69h\e[10;20s\e[3;70Hz", 3, "2:70-79=1[0,0]", 3, 72)]
    [InlineData("\e[?69h\e[10;20s\e[3;2Hz", 3, "2:2-19=1[0,0]", 3, 4)]
    public void The_right_edge_cuts(string start, int line, string places, int nextLine, int column)
    {
        var screen = Screen().Write(start + Bands(2, 600));
        Assert.Equal((places, line), (screen.Places, screen.Cursor.Line));

        screen.Write("X");

        Assert.Equal((nextLine, column), screen.Cursor);
        screen.Check();
    }

    /// <summary>What was decoded for a wider screen ends at the edge of the present one.</summary>
    [Fact]
    public void A_new_size_inside_the_data_cuts_the_picture()
    {
        var screen = Screen().Write("\e[3;5H\eP;1q!60~");
        screen.Resize(8, 24).Write("!60~\e\\");

        Assert.Equal("2:4-7=1[0,0]", screen.Places);
        screen.Check();
    }

    [Theory]
    [InlineData("\e[3;6HX", "2:4-4=1[0,0],6-7=1[2,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;6H ", "2:4-4=1[0,0],6-7=1[2,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;6H漢", "2:4-4=1[0,0],7-7=1[3,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;7H\e[K", "2:4-5=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;6H\e[1K", "2:6-7=1[2,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;1H\e[2K", "3:4-7=1[0,1]")]
    [InlineData("\e[3;6H\e[2X", "2:4-4=1[0,0],7-7=1[3,0] 3:4-7=1[0,1]")]
    [InlineData("\e[4;1H\e[J", "2:4-7=1[0,0]")]
    [InlineData("\e[3;80H\e[1J", "3:4-7=1[0,1]")]
    [InlineData("\e[2J", "")]
    [InlineData("\e[3J", "2:4-7=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;1H\e[2@", "2:6-9=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;6H\e[2@", "2:4-4=1[0,0],7-9=1[1,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;1H\e[74@", "2:78-79=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;1H\e[2P", "2:2-5=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;6H\e[2P", "2:4-4=1[0,0],5-5=1[3,0] 3:4-7=1[0,1]")]
    [InlineData("\e[1;1H\e[2L", "4:4-7=1[0,0] 5:4-7=1[0,1]")]
    [InlineData("\e[4;1H\e[1L", "2:4-7=1[0,0] 4:4-7=1[0,1]")]
    [InlineData("\e[1;1H\e[1M", "1:4-7=1[0,0] 2:4-7=1[0,1]")]
    [InlineData("\e[3;1H\e[1M", "2:4-7=1[0,1]")]
    [InlineData("\e[1S", "1:4-7=1[0,0] 2:4-7=1[0,1]")]
    [InlineData("\e[3S", "0:4-7=1[0,1]")]
    [InlineData("\e[1T", "3:4-7=1[0,0] 4:4-7=1[0,1]")]
    [InlineData("\e[1;5r\e[5;1H\n", "1:4-7=1[0,0] 2:4-7=1[0,1]")]
    [InlineData("\e[4;10r\e[10;1H\n", "2:4-7=1[0,0]")]
    [InlineData("\e[1;3r\e[3;1H\n", "1:4-7=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[?69h\e[1;6s\e[2S", "0:4-5=1[0,0] 1:4-5=1[0,1] 2:6-7=1[2,0] 3:6-7=1[2,1]")]
    [InlineData("\e[?69h\e[1;6s\e[1T", "2:6-7=1[2,0] 3:4-5=1[0,0],6-7=1[2,1] 4:4-5=1[0,1]")]
    [InlineData("\e[?69h\e[5;20s\e[3;5H\e[1L", "3:4-7=1[0,0] 4:4-7=1[0,1]")]
    [InlineData("\e[3;6H\e['}", "2:4-4=1[0,0],6-8=1[1,0] 3:4-4=1[0,1],6-8=1[1,1]")]
    [InlineData("\e[3;6H\e['~", "2:4-4=1[0,0],5-6=1[2,0] 3:4-4=1[0,1],5-6=1[2,1]")]
    [InlineData("\e[4h\e[3;6HX", "2:4-4=1[0,0],6-8=1[1,0] 3:4-7=1[0,1]")]
    [InlineData("\e[?1049h", "")]
    [InlineData("\e[?1049h\e[?1049l", "2:4-7=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[?47h\e[2J\e[?47l", "2:4-7=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e[!p", "2:4-7=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\ec", "")]
    [InlineData("\e#8", "")]
    [InlineData("\e[3;5HX\e[2b", "2:7-7=1[3,0] 3:4-7=1[0,1]")]
    [InlineData("\e[3;1H\t\t", "2:4-7=1[0,0] 3:4-7=1[0,1]")]
    [InlineData("\e]4;1;#123456\a\e[?5h", "2:4-7=1[0,0] 3:4-7=1[0,1]")]
    public void Later_output_changes_the_cells(string output, string places)
    {
        var screen = Screen().Write(Placed).Write(output);

        Assert.Equal(places, screen.Places);
        screen.Check();
    }

    [Theory]
    [InlineData("\e[?1049h" + Placed + "\e[?1049l", "")]
    [InlineData("\e[?47h" + Placed + "\e[?47l\e[?47h", "2:4-7=1[0,0] 3:4-7=1[0,1]")]
    // Entering clears the other screen.
    [InlineData("\e[?1049h" + Placed + "\e[?1049l\e[?1049h", "")]
    public void The_alternate_screen_has_its_own(string output, string places)
    {
        var screen = Screen().Write(output);

        Assert.Equal(places, screen.Places);
        screen.Check();
    }

    [Fact]
    public void Text_and_links_under_a_picture_are_gone_and_colors_stay()
    {
        var screen = Screen(12, 5)
            .Write("\e]8;;http://a/\a\e[42;1mabcdefgh\e[m\e[7mij\e[m\e]8;;\a\e[1;2H")
            .Write("\eP;1q!48~\e\\");

        Assert.Equal("a        j", screen.Text.Split('|')[0]);
        var row = screen.Screen.Rows[0];
        Assert.NotEqual(0u, row.StyleAt(0).Link);
        for (var column = 1; column < 9; column++)
        {
            Assert.Equal(0u, row.StyleAt(column).Link);
        }
        Assert.Equal("*2222222**", screen.Colors(0)[..10]);
        // Reverse colors are a background too.
        Assert.Equal(new CellStyle(0, 0, CellAttributes.Inverse, 0), row.StyleAt(8));
        screen.Check();
    }

    /// <summary>A cell keeps its text when no pixel in it is painted.</summary>
    [Fact]
    public void Text_beside_the_painted_pixels_stays()
    {
        // The second cell has no pixel, the third one only its last.
        var screen = Screen(12, 5).Write("abcd\r\eP;1q!6~!11?_\e\\");

        Assert.Equal(" b d", screen.Text.Split('|')[0]);
        Assert.Equal("0:0-0=1[0,0],2-2=1[2,0]", screen.Places);
    }

    [Theory]
    [InlineData("漢漢漢", 2, 1, "  漢_漢_")]
    [InlineData("漢漢漢", 2, 2, "    漢_")]
    [InlineData("a漢b", 1, 1, " 漢_b")]
    [InlineData("a漢b", 3, 1, "a  b")]
    [InlineData("a漢b", 2, 1, "a  b")]
    public void Half_a_wide_character_becomes_blank(string text, int column, int cells, string left)
    {
        var screen = Screen(12, 5).Write($"{text}\e[1;{column}H\eP;1q!{6 * cells}~\e\\");

        Assert.Equal(left, screen.Text.Split('|')[0]);
        screen.Check();
    }

    /// <summary>
    /// Otherwise a new width would join the row after the picture to it, and the picture there would
    /// move or be lost.
    /// </summary>
    [Fact]
    public void A_picture_ends_wrapped_text()
    {
        var screen = Screen(4, 5).Write("abcdefghijkl");
        Assert.Equal("0,1", screen.Wrapped);

        screen.Write("\e[2;4H\eP;1q!6~\e\\");
        Assert.Equal("0", screen.Wrapped);
        screen.Write("\e[2;1H\eP;1q!24~\e\\");
        Assert.Equal("", screen.Wrapped);

        screen = Screen(4, 5).Write("abcdefgh\e[2;1H\eP;1q!18~\e\\");
        Assert.Equal("0", screen.Wrapped);
    }

    [Fact]
    public void A_mark_after_a_picture_joins_nothing()
    {
        var screen = Screen(12, 5).Write("a" + Picture + "\u0301");

        Assert.Equal("a", screen.Text.Split('|')[0]);
        screen.Check();
    }

    [Theory]
    [InlineData(1, 1, 4, 4)]
    [InlineData(3, 257, 4, 256)]
    [InlineData(4, 256, 4, 256)]
    [InlineData(-5, 100_000, 4, 256)]
    public void The_size_of_a_cell_is_limited(
        int width,
        int height,
        int expected,
        int expectedHeight
    )
    {
        var screen = new TestScreen();
        Assert.Equal(new CellPixels(10, 20), screen.Interpreter.Pictures.Cell);

        screen.Interpreter.Pictures.Cell = new CellPixels(width, height);

        Assert.Equal(new CellPixels(expected, expectedHeight), screen.Interpreter.Pictures.Cell);
    }

    /// <summary>The largest picture and the smallest cell stay inside a part's 16 bits.</summary>
    [Fact]
    public void The_most_cells_of_a_picture_fit()
    {
        var screen = new TestScreen(1000, 1000, 100);
        screen.Interpreter.Pictures.Cell = new CellPixels(4, 4);

        screen.Write("\ePq\"1;1;4096;4096?\e\\");

        Assert.Equal("0-999=1[0,1023]", PictureCheck.Places(screen.Screen.Rows[999]));
        Assert.Equal((1000, 1), screen.Cursor);
        Assert.Equal(24, screen.Kept.Count);
        screen.Check();
    }

    /// <summary>A new font changes nothing of a picture that shows.</summary>
    [Fact]
    public void A_picture_keeps_the_size_of_its_cells()
    {
        var screen = Screen().Write(Placed);
        screen.Interpreter.Pictures.Cell = new CellPixels(12, 26);
        screen.Write("\e[10;5H" + Picture);

        Assert.Equal("2:4-7=1[0,0] 3:4-7=1[0,1] 9:4-5=2[0,0]", screen.Places);
        Assert.Equal(new CellPixels(6, 13), screen.Pictures.Find(1)!.Cell);
        Assert.Equal(new CellPixels(12, 26), screen.Pictures.Find(2)!.Cell);
    }

    /// <summary>Selection, search and links do not see a picture, and the text beside it is right.</summary>
    [Fact]
    public void Text_beside_a_picture_is_selected_and_found()
    {
        using var terminal = new TestTerminal(20, 4);
        terminal.Write(
            "find under\e[1;12H\e]8;;http://a/\afind\e]8;;\a\r\nnext\e[1;1H"
                + PictureCheck.Filled(10, 1)
        );

        terminal.Emulator.SelectAll();
        Assert.Equal("           find\nnext", terminal.SelectedText().TrimEnd('\n'));
        terminal.Emulator.StartSelection(5, 0, SelectionUnit.Word);
        Assert.Equal("", terminal.SelectedText().Trim());
        terminal.Emulator.StartSelection(12, 0, SelectionUnit.Word);
        Assert.Equal("find", terminal.SelectedText());
        var cells = terminal.Frame.Row(0).ToArray();
        Assert.All(cells[..11], cell => Assert.Equal((null, 0), (cell.Text, cell.Link)));
        Assert.All(cells[11..15], cell => Assert.Equal(1, cell.Link));
        terminal.Emulator.StartSearch(new TerminalSearch("find"));
        Assert.StartsWith("...........find.....|", terminal.Matches(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_picture_in_pieces_gives_the_same_screen()
    {
        var output = Encoding.UTF8.GetBytes(
            string.Concat(
                Enumerable.Repeat($"text\r\n{Picture}\e[A{PictureCheck.Dots(3, 2)}\r\n", 9)
            )
        );
        var (whole, pieces) = (new TestScreen(20, 5, 9), new TestScreen(20, 5, 9, work: 1));

        whole.Write(output);
        foreach (var value in output)
        {
            pieces.WriteOnce([value]);
        }

        Assert.NotEqual("", whole.Places);
        Assert.True(whole.Shows(pieces));
        whole.Check();
        pieces.Check();
    }

    /// <summary>A smaller cell gives the picture that arrives more columns than the region has.</summary>
    [Fact]
    public void A_new_cell_size_inside_the_data_does_not_pass_the_margin()
    {
        var screen = new TestScreen().Write("\e[?69h\e[1;8s\e[1;3H\eP;1q!60~");
        screen.Interpreter.Pictures.Cell = new CellPixels(4, 20);

        screen.Write("\e\\");

        Assert.Equal("0:2-7=1[0,0]", screen.Places);
        screen.Check();
    }

    [Fact]
    public void The_fill_ends_at_its_last_row()
    {
        var screen = new TestScreen().Write("\ePq\"1;1;20;20?----@\e\\");

        Assert.Equal("0:0-1=1[0,0] 1:0-0=1[0,1]", screen.Places);
    }

    /// <summary>The second cell starts inside a tile, and its only pixel lies in the next one.</summary>
    [Fact]
    public void A_cell_over_two_tiles_is_painted_by_either()
    {
        var screen = new TestScreen();
        screen.Interpreter.Pictures.Cell = new CellPixels(100, 100);

        screen.Write($"\eP;1q{new string('-', 21)}O\e\\");

        Assert.Equal("1:0-0=1[0,1]", screen.Places);
    }

    /// <summary>The half beside the picture keeps the background too.</summary>
    [Fact]
    public void The_other_half_of_a_wide_character_keeps_its_background()
    {
        var screen = new TestScreen().Write("\e[41m漢\e[m\r\eP;1q@\e\\");

        var row = screen.Screen.Rows[0];
        Assert.NotEqual(0u, row.StyleAt(1).Background);
        Assert.Equal(row.StyleAt(0), row.StyleAt(1));
    }

    /// <summary>The letters of the test pattern are not stored cell by cell.</summary>
    [Fact]
    public void A_picture_over_the_test_pattern_removes_the_letters()
    {
        var screen = new TestScreen(4, 2).Write("\e#8\eP;1q@\e\\");

        Assert.Equal(" EEE|EEEE", screen.Text);
        screen.Check();
    }
}
