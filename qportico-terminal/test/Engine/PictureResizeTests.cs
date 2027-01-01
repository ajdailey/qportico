using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What a new size does to pictures.</summary>
public sealed class PictureResizeTests
{
    private static readonly string _picture = PictureCheck.Filled(6, 2);

    [Theory]
    [InlineData(20, 9, "1:3-8=1[0,0] 2:3-8=1[0,1]")]
    [InlineData(40, 5, "1:3-8=1[0,0] 2:3-8=1[0,1]")]
    [InlineData(9, 5, "1:3-8=1[0,0] 2:3-8=1[0,1]")]
    [InlineData(8, 5, "1:3-7=1[0,0] 2:3-7=1[0,1]")]
    [InlineData(4, 5, "1:3-3=1[0,0] 2:3-3=1[0,1]")]
    [InlineData(3, 5, "")]
    [InlineData(20, 3, "1:3-8=1[0,0] 2:3-8=1[0,1]")]
    [InlineData(20, 1, "0:3-8=1[0,1]")]
    public void Parts_past_the_edge_are_lost(int columns, int lines, string places)
    {
        foreach (var alternate in new[] { "", "\e[?1049h" })
        {
            var screen = new TestScreen(20, 5).Write($"{alternate}\e[2;4H{_picture}");

            screen.Resize(columns, lines).Check();

            Assert.Equal(places, screen.Places);
            // What was cut does not come back.
            var kept = screen.Kept;
            screen.Resize(40, lines).Check();
            Assert.Equal(places, screen.Places);
            Assert.Equal(kept, screen.Kept);
        }
    }

    /// <summary>Rows go to the scrollback and come back with their pictures.</summary>
    [Fact]
    public void A_lower_screen_keeps_the_picture_above_it()
    {
        var screen = new TestScreen(20, 5).Write($"a\r\n{_picture}\r\nb\r\nc");
        var places = screen.Places;

        screen.Resize(20, 1).Check();
        Assert.Equal(["a", "0-5=1[0,0]", "0-5=1[0,1]", "b"], screen.Kept);
        screen.Resize(20, 5).Check();
        Assert.Equal((places, "a|||b|c"), (screen.Places, screen.Text));

        for (var i = 0; i < 20; i++)
        {
            screen.Resize(6 + i, 1 + i % 5).Check();
        }
        screen.Resize(20, 5).Check();
        Assert.Equal((places, "a|||b|c"), (screen.Places, screen.Text));
        Assert.Equal(0, screen.Pictures.Pictures.Single().Runs);
    }

    /// <summary>
    /// Text wraps beside a picture. The parts stay in the first new row, because in the others they would
    /// be in other columns.
    /// </summary>
    [Fact]
    public void Only_the_first_row_of_a_wrapped_line_keeps_its_picture()
    {
        var screen = new TestScreen(10, 6).Write($"{PictureCheck.Filled(3, 1)}\e[1;5Habcdefghijkl");
        Assert.Equal(("0:0-2=1[0,0]", "    abcdef|ghijkl||||"), (screen.Places, screen.Text));
        screen.Write($"\e[2;8H{PictureCheck.Filled(2, 1)}");
        Assert.Equal("0:0-2=1[0,0] 1:7-8=2[0,0]", screen.Places);

        screen.Resize(6, 6).Check();

        Assert.Equal(("0:0-2=1[0,0]", "    ab|cdefgh|ijkl|||"), (screen.Places, screen.Text));
        screen.Resize(20, 6).Check();
        Assert.Equal(("0:0-2=1[0,0]", "    abcdefghijkl|||||"), (screen.Places, screen.Text));
    }

    /// <summary>The parts beside the second row of a line would fit, but in other columns.</summary>
    [Theory]
    [InlineData(6, "    ab|cdef|ijkl|||")]
    [InlineData(20, "    abcdef  ijkl|||||")]
    public void A_picture_in_the_second_row_of_a_line_is_lost(int columns, string text)
    {
        var screen = new TestScreen(10, 6).Write(
            $"{PictureCheck.Filled(3, 1)}\e[1;5Habcdefghijkl\e[2;1H{PictureCheck.Filled(2, 1)}"
        );
        Assert.Equal("0:0-2=1[0,0] 1:0-1=2[0,0]", screen.Places);

        screen.Resize(columns, 6).Check();

        Assert.Equal(("0:0-2=1[0,0]", text), (screen.Places, screen.Text));
        Assert.Equal(1, screen.Pictures.Count);
    }

    /// <summary>
    /// Without the rule the rows of the picture are cut before the scrollback takes the ones above.
    /// </summary>
    [Fact]
    public void A_picture_below_the_cursor_is_no_blank_row()
    {
        var screen = new TestScreen(20, 5).Write($"a\r\nb\r\n\n{_picture}\e[2;1H");

        screen.Resize(20, 4).Check();

        Assert.Equal(["a"], screen.Kept);
        Assert.Equal("2:0-5=1[0,0] 3:0-5=1[0,1]", screen.Places);
    }

    /// <summary>Pictures are part of the rows that keep their width past the work limit.</summary>
    [Fact]
    public void Old_rows_keep_their_pictures()
    {
        var screen = new TestScreen(200, 5, int.MaxValue).Write(_picture + "\r\n");
        var line = string.Concat(Enumerable.Repeat("\e[31mx\e[32my", 98)) + "\r\n";
        for (var i = 0; i < 3000; i++)
        {
            screen.Write(line);
        }

        screen.Resize(4, 5).Check();

        Assert.Equal(["0-5=1[0,0]", "0-5=1[0,1]"], screen.Kept[..2]);
        screen.Write("\e[3J").Check();
        Assert.Equal(0, screen.Pictures.Count);
    }

    /// <summary>
    /// The runs of a row are short, but all its cells are read and written. Whole pages keep their width.
    /// </summary>
    [Fact]
    public void Rows_with_a_small_picture_count_their_cells()
    {
        var screen = new TestScreen(1000, 5, int.MaxValue);
        screen.Write(string.Concat(Enumerable.Repeat(PictureCheck.Dots(1, 1) + "\r\n", 9000)));

        screen.Resize(999, 5);

        var scrollback = screen.Screen.Scrollback;
        Assert.InRange(scrollback.End - scrollback.FirstOf(999), 1, Resizer.MostWork / 500);
        screen.Check();
    }

    /// <summary>
    /// A screen of the largest size where every cell shows another place. Its newest rows are wrapped,
    /// the others go to the scrollback as they are, and the time stays bounded.
    /// </summary>
    [Fact]
    public void A_screen_full_of_parts_is_wrapped_within_the_work_limit()
    {
        var screen = new TestScreen(1000, 1000, 2000);
        screen.Interpreter.Pictures.Cell = new CellPixels(4, 4);
        screen.Write("\ePq\"1;1;4000;4000?\e\\");
        var rows = screen.Screen.Rows;
        for (var line = 0; line < 1000; line++)
        {
            var parts = rows[line].Pictures!.Parts.ToArray();
            Array.Reverse(parts);
            rows[line].Cover(0, parts, screen.Pictures);
        }

        screen.Resize(999, 1000);

        Assert.Equal(999, screen.Screen.Columns);
        // Three words for each part, and half a unit for each cell.
        Assert.InRange(
            screen.Screen.Scrollback.FirstOf(999) - screen.Screen.Scrollback.First,
            1000 - Resizer.MostWork / 3400,
            1000 - Resizer.MostWork / 3600
        );
        screen.Check();
    }
}
