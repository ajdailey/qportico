namespace QPortico.Terminal.Tests.Engine;

/// <summary>The rows that are kept, and the style of the cells that appear.</summary>
public sealed class ScrollerTests
{
    private const string Rows = "1\r\n2\r\n3\r\n4";

    [Theory]
    [InlineData("\n", "1")]
    [InlineData("\eD", "1")]
    [InlineData("\eE", "1")]
    [InlineData("\e[S", "1")]
    [InlineData("\e[2S", "1,2")]
    [InlineData("\e[9S", "1,2,3,4")]
    [InlineData("\e[65535S", "1,2,3,4")]
    [InlineData("\e[1;3r\e[3;1H\n", "1")]
    [InlineData("\e[2;4r\e[4;1H\n", "")]
    [InlineData("\e[H\e[M", "1")]
    [InlineData("\e[H\e[2M", "1,2")]
    [InlineData("\e[2H\e[M", "")]
    [InlineData("\e[1;2r\e[M", "1")]
    [InlineData("\e[?69h\e[1;5s\e[M", "")]
    [InlineData("\e[H\eM", "")]
    [InlineData("\e[2J", "")]
    [InlineData("\e[?69h\e[1;5s\e[S", "")]
    [InlineData("\e[?47h\n\n\e[3S\e[?47l", "")]
    public void Rows_that_scroll_out_at_the_top_are_kept_in_order(string output, string kept) =>
        Assert.Equal(kept, string.Join(',', new TestScreen(10, 4).Write(Rows + output).Kept));

    [Fact]
    public void A_kept_row_says_that_its_text_goes_on()
    {
        Assert.Equal(["abc\\"], new TestScreen(3, 1).Write("abcd").Kept);
        Assert.Equal(["abc\\", "d"], new TestScreen(3, 2).Write("abcd\r\ne\r\nf").Kept);
        Assert.Equal(["abc"], new TestScreen(3, 1).Write("abc\r\nd").Kept);
    }

    [Theory]
    [InlineData("\n", 3, "444444")]
    [InlineData("\e[H\eM", 0, "444444")]
    [InlineData("\e[S", 3, "444444")]
    [InlineData("\e[T", 0, "444444")]
    [InlineData("\e[H\e[L", 0, "444444")]
    [InlineData("\e[H\e[M", 3, "444444")]
    [InlineData("\e[H\e[J", 2, "444444")]
    [InlineData("\e[H\e[2J", 0, "444444")]
    [InlineData("\e[H\e[1J", 0, "4.....")]
    [InlineData("\e[1;3H\e[K", 0, "..4444")]
    [InlineData("\e[1;3H\e[1K", 0, "444...")]
    [InlineData("\e[1;2H\e[2X", 0, ".44...")]
    [InlineData("\e[1;2H\e[2@", 0, ".44...")]
    [InlineData("\e[1;2H\e[2P", 0, "....44")]
    [InlineData("\e[1;2H\e['}", 3, ".4....")]
    [InlineData("\e[1;2H\e['~", 3, ".....4")]
    [InlineData("\e[ @", 3, ".....4")]
    [InlineData("\e[ A", 3, "4.....")]
    [InlineData("\e[H\e6", 1, "4.....")]
    [InlineData("\e[1;6H\e9", 1, ".....4")]
    [InlineData("\e[?69h\e[2;4s\e[S", 3, ".444..")]
    [InlineData("\e[?69h\e[2;4s\e[T", 0, ".444..")]
    [InlineData("\e[?69h\e[2;4s\e[1;2H\e[P", 0, "...4..")]
    [InlineData("\e[H\e[4hx", 0, "*.....")]
    [InlineData("\e#8", 0, "......")]
    public void New_cells_take_only_the_background(string output, int line, string colors) =>
        Assert.Equal(
            colors,
            new TestScreen(6, 4).Write($"{Rows}\e[1;4;31;44m{output}").Colors(line)
        );

    [Theory]
    [InlineData("\e[1;1Hx", "*4..", "x")]
    [InlineData("\e[1;2Hx", "4*..", " x")]
    [InlineData("\e[1;2H\e[P", "4...", "")]
    [InlineData("\e[1;2H\e[X", "44..", "")]
    public void The_other_half_of_a_cut_character_takes_the_background(
        string output,
        string colors,
        string text
    )
    {
        var screen = new TestScreen(4, 1).Write($"漢\e[1;31;44m{output}");

        // The deleted cell moves a blank of the row's end in.
        var expected = output.EndsWith('P') ? "4..4" : colors;
        Assert.Equal((expected, text), (screen.Colors(0), screen.Text));
    }

    /// <summary>Each row holds a wide character across each side of the region.</summary>
    [Theory]
    [InlineData("\e[S")]
    [InlineData("\e[T")]
    [InlineData("\e[3;1H\e[1;3H\e[L")]
    [InlineData("\e[1;3H\e[M")]
    [InlineData("\e[ @")]
    [InlineData("\e[ A")]
    public void Wide_characters_across_the_margins_are_cut(string sequence)
    {
        var screen = new TestScreen(8, 3).Write("a漢b漢c\r\na漢b漢c\r\na漢b漢c");

        screen.Write($"\e[?69h\e[3;5s\e[1;3H{sequence}");

        screen.Check();
        Assert.All(Enumerable.Range(0, 3), line =>
            Assert.DoesNotContain('漢', screen.Show(screen.Screen.Rows[line]))
        );
    }

    [Fact]
    public void Cells_the_cursor_skips_keep_their_style()
    {
        var screen = new TestScreen(20, 1).Write("a\e[44m\tb\e[1;12Hc");

        Assert.Equal("........4..4........", screen.Colors(0).Replace('*', '4'));
        Assert.Equal("a       b  c", screen.Text);
    }

    /// <summary>A region of the smallest size, whose counts are larger than it.</summary>
    [Theory]
    [InlineData("\e[65535S")]
    [InlineData("\e[65535T")]
    [InlineData("\e[65535L")]
    [InlineData("\e[65535M")]
    [InlineData("\e[65535@")]
    [InlineData("\e[65535P")]
    [InlineData("\e[65535X")]
    [InlineData("\e[65535'}")]
    [InlineData("\e[65535'~")]
    [InlineData("\e[65535 @")]
    [InlineData("\e[65535 A")]
    [InlineData("\e[65535I")]
    [InlineData("\e[65535Z")]
    [InlineData("\e[65535;65535H")]
    [InlineData("\e[65535a\e[65535e")]
    [InlineData("\e[65535b")]
    public void A_count_past_the_region_changes_only_the_region(string sequence)
    {
        var start = "aaaaa\r\nbbbbb\r\nccccc\r\nddddd\r\neeeee\e[?69h\e[2;3s\e[3;4r\e[3;2Hx\e[3;2H";

        var screen = new TestScreen(5, 5).Write(start + sequence);

        screen.Check();
        var rows = screen.Text.Split('|');
        Assert.Equal(("aaaaa", "bbbbb", "eeeee"), (rows[0], rows[1], rows[4]));
        var isErase = sequence.EndsWith('X');
        foreach (var (row, letter) in new[] { (rows[2], 'c'), (rows[3], 'd') })
        {
            Assert.Equal(letter, row[0]);
            Assert.EndsWith(isErase && letter == 'c' ? "" : $"{letter}{letter}", row);
        }
    }
}
