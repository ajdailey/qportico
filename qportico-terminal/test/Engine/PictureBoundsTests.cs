using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// The work and the memory of hostile pictures. The collection keeps other tests from running, because
/// one of them measures the memory of the process.
/// </summary>
[Collection(nameof(MemoryTests))]
public sealed class PictureBoundsTests
{
    private const int Megabyte = 1 << 20;

    /// <summary>What one sequence can do at most on the largest screen, with the smallest cell.</summary>
    private const int LargestSequence = 9_000_000;

    /// <summary>A size that covers the largest screen, with a fill and no data.</summary>
    private const string Whole = "\ePq\"1;1;4096;4096?\e\\";

    /// <summary>One cell.</summary>
    private const string Dot = "\eP;1q@\e\\";

    [Theory]
    [InlineData("\e[H", Whole)]
    [InlineData("\e[1000H", Whole)]
    [InlineData("\e[?69h\e[2;999s\e[1000;2H", Whole)]
    [InlineData("\e[999;1000r\e[?69h\e[2;999s\e[1000;2H", Whole)]
    [InlineData("\e[1;2r\e[1000H", Whole)]
    [InlineData("\e[H", Whole + "\e[2J")]
    [InlineData("\e[H", Whole + "\e[1000S")]
    [InlineData("\e[H", Whole + "\e[?1049h" + Whole + "\e[?1049l")]
    [InlineData("\e[H", Whole + "\ec")]
    [InlineData("\e[H", Whole + "\e['}")]
    [InlineData("\e[H", Whole + "\e[H\eP;1q\"1;1;4096;4096@\e\\")]
    [InlineData("", Dot)]
    [InlineData("", Dot + "\n")]
    [InlineData("", Dot + "\e[1000S")]
    [InlineData("\e[?69h\e[1;2s\e[1000H", Dot + "\n")]
    [InlineData("", Dot + "\e[C")]
    [InlineData("", Dot + "\e[C" + Dot + "\e[3J")]
    public void Work_ends_a_write_early(string start, string repeated)
    {
        foreach (var scrollback in new[] { 0, int.MaxValue })
        {
            var screen = new TestScreen(1000, 1000, scrollback, pool: new PagePool(40));
            screen.Interpreter.Pictures.Cell = new CellPixels(4, 4);
            screen.Write(start);
            var output = Encoding.ASCII.GetBytes(
                string.Concat(Enumerable.Repeat(repeated, 1_000_000 / repeated.Length))
            );
            for (var (at, calls) = (0, 0); calls < 8; calls++)
            {
                var read = screen.WriteOnce(output.AsSpan(at));
                Assert.InRange(read, 1, output.Length - at - 1);
                Assert.InRange(
                    screen.Budget.Done,
                    WorkBudget.Limit,
                    WorkBudget.Limit + LargestSequence
                );
                at += read;
            }
            screen.Check();
        }
    }

    /// <summary>
    /// The most that the end of one picture can do: it is as large as possible, and in half of its rows
    /// of pixels the one below shows. On the largest screen this takes 60 ms.
    /// </summary>
    [Fact]
    public void Copying_older_pixels_is_bounded()
    {
        var bands = string.Concat(Enumerable.Repeat("!4096U-", SixelCanvas.MostSide / 6));
        var screen = new TestScreen(1000, 1000, 0).Write(Whole + "\e[H\eP;1q" + bands);

        screen.WriteOnce("\e\\"u8);

        const int Cells = 410 * 205;
        const int Copied = 10 * (WorkBudget.PixelRow + 10);
        const int CellWork = 20 * WorkBudget.PixelRow + Copied + 2 * WorkBudget.PictureCell;
        Assert.Equal(2u, screen.Screen.Rows[0].PartAt(0).Picture);
        Assert.InRange(screen.Budget.Done, Cells * CellWork * 9 / 10, Cells * CellWork * 11 / 10);
    }

    /// <summary>Each call counts at least the cells of the pictures it looks at.</summary>
    [Theory]
    [InlineData("\ePq\"1;1;400;800?\e\\", 1600 * WorkBudget.PictureCell)]
    [InlineData("\eP;1q\"1;1;400;800@\e\\", 1600 * WorkBudget.PictureCell)]
    [InlineData(
        "\ePq\"1;1;400;800?\e\\\e[H\eP;1q\"1;1;400;800@\e\\",
        3200 * WorkBudget.PictureCell
    )]
    public void Work_is_counted(string sequence, int least)
    {
        var screen = new TestScreen(40, 40);

        screen.WriteOnce(Encoding.ASCII.GetBytes(sequence));

        Assert.InRange(screen.Budget.Done, least, 2 * least + 40 * WorkBudget.SlowRow + 10_000);
    }

    /// <summary>A new size after a hostile mix does no more than the work for a new size.</summary>
    [Fact]
    public void Resizes_of_many_small_pictures_keep_the_counts()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        var screen = new TestScreen(200, 60, int.MaxValue, pool: new PagePool(20));
        var mix = new StringBuilder();
        for (var i = 0; i < 3000; i++)
        {
            mix.Append(
                random.Next(4) switch
                {
                    0 => $"\e[{random.Next(1, 61)};{random.Next(1, 201)}H",
                    1 => $"\e[{random.Next(1, 9)}S",
                    2 => $"\e[?69h\e[{random.Next(1, 50)};{random.Next(60, 200)}s\e[S\e[?69l",
                    _ => "\n",
                }
            );
            mix.Append(PictureCheck.Dots(random.Next(1, 9), 1));
        }
        var output = mix.ToString();

        foreach (
            var (columns, lines) in new[] { (1, 60), (200, 1), (1000, 9), (77, 60), (200, 60) }
        )
        {
            screen.Write(output);
            Assert.InRange(screen.Pictures.Count, 2, PictureStore.Most);
            screen.Resize(columns, lines).Check();
        }

        screen.Write("\ec").Check();
        Assert.Equal((0, 0L), (screen.Pictures.Count, screen.Pictures.Bytes));
    }

    /// <summary>
    /// Large pictures without end, then small ones, each with text that fills the scrollback. The
    /// process needs what the limits say, and the pictures give all of it back.
    /// </summary>
    [Theory]
    [InlineData("!1000~", 40)]
    [InlineData("!65~", 1)]
    [InlineData("@", 1)]
    public void Endless_pictures_stay_within_their_memory(string band, int bands)
    {
        const int Pages = 400;
        var pool = new PagePool(Pages);
        var picture = $"\eP;1q{string.Concat(Enumerable.Repeat(band + "-", bands))}\e\\";
        var line = new string('x', 190) + "\r\n";
        var output = Encoding.ASCII.GetBytes(
            string.Concat(Enumerable.Repeat(picture + "\r\n" + line, 20_000 / (bands * 4) + 1))
        );
        var before = LiveMemory.Measure();
        var screen = new TestScreen(200, 60, int.MaxValue, pool: pool);
        var highest = 0L;
        for (var i = 0; i < 12; i++)
        {
            screen.Write(output);
            highest = Math.Max(highest, screen.Pictures.Bytes);
            Assert.InRange(
                pool.Count * (long)Page.Bytes + screen.Pictures.Bytes,
                0,
                Pages * (long)Page.Bytes
            );
        }
        Assert.InRange(highest, 4096 * 7680L, PictureStore.MostBytes);

        var used = LiveMemory.Measure() - before;

        var counted = pool.Count * (long)Page.Bytes + screen.Pictures.Bytes;
        // Without a lower limit, because memory of earlier tests can go in between.
        Assert.InRange(used, long.MinValue, counted * 11 / 10 + 6 * Megabyte);
        screen.Write("\e[2J\e[3J");
        Assert.Equal((0, 0L), (screen.Pictures.Count, screen.Pictures.Bytes));
        used = LiveMemory.Measure() - before;
        Assert.InRange(used, long.MinValue, pool.Count * (long)Page.Bytes + 6 * Megabyte);
    }

    /// <summary>Text on rows without a picture allocates nothing while pictures show.</summary>
    [Fact]
    public void Text_below_a_picture_allocates_nothing()
    {
        var screen = new TestScreen(80, 24, 0).Write(PictureCheck.Dots(9, 3) + "\e[5;24r\e[24H");
        var output = Encoding.ASCII.GetBytes(
            string.Concat(Enumerable.Repeat("The quick \e[31mbrown\e[m fox\e[K\r\n", 500))
        );
        screen.Write(output);

        var allocated = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            screen.Write(output);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, allocated);
        Assert.Equal(1, screen.Pictures.Count);
    }

    /// <summary>A part that moves is added and removed: 38 rows of 38 cells here.</summary>
    [Fact]
    public void Moved_parts_are_counted()
    {
        Assert.InRange(Work(PictureCheck.Filled(40, 40)) - Work(""), 2 * 38 * 38, 4 * 38 * 38);

        static long Work(string picture)
        {
            var screen = new TestScreen(40, 40).Write(picture + "\e[?69h\e[2;39s\e[1;39r");
            screen.WriteOnce("\e[S"u8);
            return screen.Budget.Done;
        }
    }

    /// <summary>Clearing the scrollback does not look at each of its rows.</summary>
    [Fact]
    public void Clearing_the_scrollback_takes_no_work_for_its_rows()
    {
        var screen = new TestScreen(20, 5, 5000);
        screen.Write(string.Concat(Enumerable.Repeat(PictureCheck.Filled(3, 5) + "\r\n", 500)));
        Assert.True(screen.Pictures.HasRuns);

        screen.WriteOnce("\e[3J"u8);

        Assert.InRange(screen.Budget.Done, 0, 100);
        screen.Check();
    }

    /// <summary>All cells of a row are read for its pictures, also where it has no text.</summary>
    [Fact]
    public void Storing_a_row_with_a_picture_counts_its_cells()
    {
        var (row, packer) = (new Row(1000), new RowPacker());
        row.Cover(0, [new PicturePart(1, 0, 0)], null);

        packer.Pack(row, new ScreenText(new Clusters(), new LinkTable()));

        Assert.InRange(packer.Work, 1000, 1100);
    }
}
