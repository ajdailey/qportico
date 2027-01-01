using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>A picture over another one: where the new one is transparent, the old one shows.</summary>
public sealed class OlderPixelsTests
{
    private static TestScreen Screen(int width, int height)
    {
        var screen = new TestScreen(20, 5);
        screen.Interpreter.Pictures.Cell = new CellPixels(width, height);
        return screen;
    }

    private static string Show(TestScreen screen) =>
        PictureProbe.Show(screen.Pictures.Pictures.Last().Pixels);

    [Fact]
    public void Old_pixels_show_where_the_new_ones_are_transparent()
    {
        var screen = Screen(4, 4)
            .Write("\eP;1q#1;2;100;0;0#1!8~\e\\")
            .Write("\r\e[A\eP;1q#1;2;0;100;0#1A?@\e\\");

        // The first cell belongs to the new picture, which got the old pixels of the whole cell.
        Assert.Equal("0:0-0=2[0,0],1-1=1[1,0] 1:0-1=1[0,1]", screen.Places);
        Assert.Equal("rrgr|grrr|rrrr|rrrr", Show(screen));
        screen.Check();
        Assert.Equal(
            "rrrrrrrr|rrrrrrrr|rrrrrrrr|rrrrrrrr|rrrrrrrr|rrrrrrrr",
            PictureProbe.Show(screen.Pictures.Find(1)!.Pixels)
        );
    }

    /// <summary>The place in the old picture counts, not that on the screen.</summary>
    [Fact]
    public void A_moved_cell_gives_its_own_pixels()
    {
        var screen = Screen(4, 4)
            .Write("\eP;1q#1;2;100;0;0#2;2;0;0;100#1!4~#2~?~?\e\\")
            .Write("\e[1;1H\e[4P\e[1;1H")
            .Write("\eP;1q#1;2;100;0;0#1!4~#2;2;0;0;100#2~?~?\e\\\e[1;1H\e[1P\e[1;1H")
            .Write("\eP;1q#3;2;0;100;0#3!3?@\e\\");

        Assert.Equal("0:0-0=3[0,0]", screen.Places.Split(' ')[0]);
        Assert.Equal("b.bg|b.b.|b.b.|b.b.", Show(screen));
        screen.Check();
    }

    [Fact]
    public void Transparent_and_filled_pixels_are_not_copied_twice()
    {
        // A new picture with a fill has no transparent pixel in it.
        var screen = Screen(4, 4)
            .Write("\eP;1q#1;2;100;0;0#1!4~\e\\\e[1;1H")
            .Write("\ePq#0;2;0;0;100\"1;1;4;4?\e\\");
        Assert.Equal("bbbb|bbbb|bbbb|bbbb", Show(screen));

        // Neither picture has the pixels of the right half.
        screen = Screen(4, 4)
            .Write("\eP;1q#1;2;100;0;0#1NN\e\\\e[1;1H")
            .Write("\eP;1q#2;2;0;100;0#2@\e\\");
        Assert.Equal("gr|rr|rr|rr", Show(screen));
    }

    /// <summary>The fill of the old picture shows as its painted pixels do.</summary>
    [Fact]
    public void The_fill_of_the_old_picture_is_copied()
    {
        var screen = Screen(4, 4)
            .Write("\ePq#0;2;0;0;100\"1;1;3;3?\e\\\e[1;1H")
            .Write("\eP;1q#2;2;0;100;0#2@\e\\");

        Assert.Equal("gbb|bbb|bbb", Show(screen));
    }

    [Theory]
    [InlineData(4, 8, "gr|rr|rr|rr|bb|bb|bb|bb")]
    [InlineData(8, 4, "grrr|rrrr|bbbb|bbbb")]
    [InlineData(8, 8, "grrr|rrrr|rrrr|rrrr|bbbb|bbbb|bbbb|bbbb")]
    public void Pixels_of_another_cell_size_are_scaled(int width, int height, string expected)
    {
        // The left half is painted, red above and blue below.
        var screen = Screen(4, 4).Write("\eP;1q#1;2;100;0;0#2;2;0;0;100#1BB$#2KK\e\\\e[1;1H");
        screen.Interpreter.Pictures.Cell = new CellPixels(width, height);
        screen.Write("\eP;1q#2;2;0;100;0#2@\e\\");

        Assert.Equal(expected, Show(screen));
        screen.Check();
    }

    /// <summary>The cell lies on four tiles, three of which only the old pixels need.</summary>
    [Fact]
    public void Old_pixels_can_need_more_memory()
    {
        var screen = Screen(100, 100)
            .Write(
                "\eP;1q#1;2;100;0;0#1"
                    + string.Join('-', Enumerable.Repeat("!100~", 17))
                    + "\e\\\e[1;1H"
            );
        var before = screen.Pictures.Bytes;

        screen.Write("\eP;1q#2;2;0;100;0#2@\e\\");

        var picture = screen.Pictures.Pictures.Last();
        Assert.Equal((100, 100), (picture.Pixels.Width, picture.Pixels.Height));
        Assert.Equal(4 * SixelCanvas.TileBytes + 12, picture.Pixels.Bytes);
        Assert.Equal(before + picture.Pixels.Bytes, screen.Pictures.Bytes);
        var pixels = PictureProbe.Pixels(picture.Pixels);
        Assert.Equal(0xFF00_FF00, pixels[0]);
        Assert.All(pixels.Skip(1), pixel => Assert.Equal(0xFFFF_0000, pixel));
        screen.Check();
    }

    /// <summary>No tile, no pixels: the old picture would otherwise take the memory of the new one.</summary>
    [Fact]
    public void Without_memory_the_old_pixels_are_left_out()
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(
            b,
            null,
            5 * SixelCanvas.TileBytes + 20
        ));
        screen.Interpreter.Pictures.Cell = new CellPixels(100, 100);
        screen.Write(
            "\eP;1q#1;2;100;0;0#1"
                + string.Join('-', Enumerable.Repeat("!100~", 10))
                + "\e\\\e[1;1H"
        );
        screen.Write("\e[1;2H\eP;1q#1;2;100;0;0#1!100~\e\\\e[1;1H\eP;1q#2;2;0;100;0#2@\e\\");

        // The oldest went for the first tile that was missing, but its pixels are still read.
        Assert.Equal([2u, 3u], screen.Pictures.Pictures.Select(picture => picture.Number));
        Assert.InRange(screen.Pictures.Bytes, 0, 5 * SixelCanvas.TileBytes + 20);
        screen.Check();
    }

    /// <summary>It would else take memory that nothing gives back.</summary>
    [Fact]
    public void An_empty_frame_takes_no_old_pixels()
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(b, null, 20_000));
        screen.Write("\eP;1q@\e\\\eP;1q!129~\e\\");

        Assert.Equal("0:0-12=2[0,0]", screen.Places);
        Assert.Equal((0, 0L), (screen.Pictures.Count, screen.Pictures.Bytes));

        // The same when the old picture is still there.
        var all = new PictureBudget(20_000);
        Assert.True(all.TryTake(SixelCanvas.TileBytes));
        var next = new TestScreen(store: b => new PictureStore(b, all));
        next.Write("\eP;1q@\e\\")
            .Interpreter.Pictures.Receive(new DecodedPicture(1, 1, [], [], 0, 0, 0));
        Assert.Equal("0:0-0=2[0,0]", next.Places);
        Assert.Equal((0, 0L), (next.Pictures.Count, next.Pictures.Bytes));
    }

    /// <summary>An empty frame has no pixels to copy.</summary>
    [Fact]
    public void A_dropped_picture_gives_nothing()
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(b, null, 1 << 20, 1));
        screen.Write("\eP;1q!9~\e\\\e[1;5H\eP;1q@\e\\\e[1;1H\eP;1q#2;2;0;100;0#2@\e\\");

        Assert.Equal("g", Show(screen));
        Assert.Equal(1, screen.Pictures.Count);
        screen.Check();
    }

    /// <summary>With a full table an old color paints as the one before, and nothing is counted twice.</summary>
    [Fact]
    public void A_full_table_takes_no_further_color()
    {
        var data = new System.Text.StringBuilder("\eP;1q");
        for (var i = 0; i < 65_535; i++)
        {
            data.Append(
                System.Globalization.CultureInfo.InvariantCulture,
                $"#1;2;{i % 101};{i / 101 % 101};{i / 10_201}@{(i % 199 == 198 ? "$-" : "")}"
            );
        }
        var screen = new TestScreen(20, 100);
        screen.Write("\eP;1q#1;2;99;99;99#1!200~\e\\\e[1;1H").Write(data + "\e\\");

        var picture = screen.Pictures.Pictures.Last().Pixels;
        Assert.Equal(65_536, picture.Colors.Length);
        Assert.NotEqual(0u, PictureProbe.Pixels(picture)[picture.Width]);
        screen.Check();
    }

    /// <summary>The place in the old picture is counted in its own cells.</summary>
    [Fact]
    public void A_later_cell_of_a_picture_with_another_cell_size_is_found()
    {
        // The cell in the second row and column is blue, the others are red.
        var screen = Screen(4, 4)
            .Write("\eP;1q#1;2;100;0;0#2;2;0;0;100#1!4~!4N$#2!4?!4o-#1!4B#2!4B\e\\\e[2;2H");
        screen.Interpreter.Pictures.Cell = new CellPixels(8, 8);
        screen.Write("\eP;1q#2;2;0;100;0#2@\e\\");

        var rest = string.Concat(Enumerable.Repeat("|bbbbbbbb", 7));
        Assert.Equal("gbbbbbbb" + rest, Show(screen));
    }

    /// <summary>
    /// One small cell of the older picture fills a large one, which needs 25 tiles. When all others are
    /// gone, the picture that is placed keeps what it has.
    /// </summary>
    [Fact]
    public void The_picture_that_is_placed_never_goes_for_its_own_pixels()
    {
        const int Limit = 5 * SixelCanvas.TileBytes;
        var screen = new TestScreen(store: b => new PictureStore(b, null, Limit));
        screen.Interpreter.Pictures.Cell = new CellPixels(4, 4);
        screen.Write("\eP;1q#1;2;100;0;0#1!4N\e\\");
        screen.Interpreter.Pictures.Cell = new CellPixels(256, 256);

        screen.Write("\eP;1q#2;2;0;100;0#2@\e\\");

        var picture = Assert.Single(screen.Pictures.Pictures);
        Assert.Equal((2u, 1), (picture.Number, picture.Cells));
        Assert.Equal(picture.Pixels.Bytes, screen.Pictures.Bytes);
        Assert.InRange(screen.Pictures.Bytes, 4 * SixelCanvas.TileBytes, Limit);
        Assert.Equal(0xFF00_FF00, PictureProbe.Pixels(picture.Pixels)[0]);
        screen.Check();
    }

    /// <summary>The last cell goes past the largest side: 410 columns of 10 pixels, 205 rows of 20.</summary>
    [Fact]
    public void Old_pixels_do_not_make_a_picture_too_large()
    {
        var screen = new TestScreen(1000, 1000, 0);
        screen.Write("\e[205;410H" + PictureCheck.Filled(1, 1) + "\e[H");

        screen.Write($"\eP;1q\"1;1;4096;4096{new string('-', 682)}!4095?G\e\\");

        Assert.Equal(2u, screen.Screen.Rows[204].PartAt(409).Picture);
        var pixels = screen.Pictures.Find(2)!.Pixels;
        Assert.Equal((SixelCanvas.MostSide, SixelCanvas.MostSide), (pixels.Width, pixels.Height));
        Span<ushort> found = stackalloc ushort[6];
        pixels.Read(4090, 4095, found);
        Assert.False(found.Contains(ColorTable.Transparent));
    }
}
