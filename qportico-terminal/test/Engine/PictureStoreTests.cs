using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;
using static System.FormattableString;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The memory of pictures: what counts, when it is freed, and what goes at a limit.</summary>
public sealed class PictureStoreTests
{
    /// <summary>The bytes of a tile of 64 by 60 pixels.</summary>
    private const int Tile = 7680;

    /// <summary>The bytes of <see cref="Dot"/>: a tile, the transparent color and one more.</summary>
    private const int DotBytes = Tile + 8;

    /// <summary>One cell.</summary>
    private const string Dot = "\eP;1q@\e\\";

    /// <summary>Every way in which the last cell or row of a picture goes.</summary>
    [Theory]
    [InlineData("\e[Aabc\n\b\b\b   ")]
    [InlineData("\e[A\e[J")]
    [InlineData("\e[2J")]
    [InlineData("\e[H\e[3M\e[3J")]
    [InlineData("\e[2;5r\e[9S")]
    [InlineData("\e[2;5r\e[9T")]
    [InlineData("\e[?69h\e[1;3s\e[9S")]
    [InlineData("\e[?69h\e[1;3s\e[9T")]
    [InlineData("\r\e[A\e[20@\n\e[20@")]
    [InlineData("\r\e[A\e[3P\n\e[3P")]
    [InlineData("\r\e[20'}")]
    [InlineData("\r\e[3'~")]
    [InlineData("\e#8")]
    [InlineData("\ec")]
    [InlineData("\e[9S\e[3J")]
    // The scrollback has 6 rows.
    [InlineData("\e[9S\e[5S")]
    [InlineData("\r\e[A\eP;;q#0;2;0;0;0\"1;1;30;40?\e\\\e[2J")]
    public void A_picture_is_freed_with_its_last_part(string output)
    {
        var all = new PictureBudget();
        var screen = new TestScreen(20, 5, 6, store: budget => new PictureStore(budget, all));
        screen.Write("\e[2;1H" + PictureCheck.Dots(3, 2));
        Assert.Equal((1, DotBytes), (screen.Pictures.Count, screen.Pictures.Bytes));

        foreach (var value in Encoding.UTF8.GetBytes(output))
        {
            Assert.InRange(screen.Pictures.Count, 0, 2);
            screen.WriteOnce([value]);
            screen.Check();
        }

        Assert.Equal((0, 0L, 0L), (screen.Pictures.Count, screen.Pictures.Bytes, all.Used));
    }

    /// <summary>One cell or one stored row is enough to keep it.</summary>
    [Theory]
    [InlineData("\e[J", 1)]
    [InlineData("\e[?1049h\e[2J", 1)]
    [InlineData("\e[9S", 1)]
    [InlineData("\e[9S\e[3S", 1)]
    [InlineData("\e[2S\e[2J\e[H", 1)]
    [InlineData("\e[2S\e[3J", 1)]
    [InlineData("\e[!p", 1)]
    public void A_picture_stays_while_a_part_does(string output, int count)
    {
        var screen = new TestScreen(20, 5, 6).Write("\e[2;1H" + PictureCheck.Dots(3, 2) + output);

        Assert.Equal(count, screen.Pictures.Count);
        screen.Check();
    }

    [Theory]
    [InlineData(20, 1, 1)]
    [InlineData(4, 5, 0)]
    [InlineData(5, 5, 1)]
    [InlineData(1, 1, 0)]
    public void A_new_size_frees_what_it_cuts(int columns, int lines, int count)
    {
        var all = new PictureBudget();
        var screen = new TestScreen(20, 5, store: budget => new PictureStore(budget, all));
        screen.Write("\e[2;5H" + Dot + "\e[?1049h\e[2;5H" + Dot);
        Assert.Equal(2, screen.Pictures.Count);

        screen.Resize(columns, lines).Check();

        // The alternate screen has no scrollback; its cursor row stays.
        Assert.Equal(2 * count, screen.Pictures.Count);
        Assert.Equal(all.Used, screen.Pictures.Bytes);
    }

    /// <summary>The page is used again, and the rows on it do not count any more.</summary>
    [Fact]
    public void A_picture_is_freed_with_its_page()
    {
        var pool = new PagePool(3);
        var screen = new TestScreen(20, 5, int.MaxValue, pool: pool).Write(Dot + "\e[9S");
        var line = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("text\r\n", 1000)));
        for (var i = 0; screen.Rows.First == 0; i++)
        {
            Assert.Equal(1, screen.Pictures.Count);
            Assert.InRange(i, 0, 200);
            screen.Write(line);
        }

        Assert.Equal((0, 0L), (screen.Pictures.Count, screen.Pictures.Bytes));
        Assert.False(screen.Pictures.HasRuns);
    }

    [Theory]
    [InlineData("\u0018")]
    [InlineData("\u001A")]
    [InlineData("\e[m")]
    [InlineData("\ec")]
    [InlineData("\e]0;x\a")]
    public void A_picture_counts_while_it_is_decoded(string cancel)
    {
        var all = new PictureBudget();
        var screen = new TestScreen(20, 5, store: budget => new PictureStore(budget, all));
        screen.Write("\eP;1q~#1~!60~");
        Assert.Equal((0, Tile + 12), (screen.Pictures.Count, screen.Pictures.Bytes));
        Assert.Equal(all.Used, screen.Pictures.Bytes);
        screen.Write("!64~#1;2;1;2;3~");
        Assert.Equal(2 * Tile + 16, screen.Pictures.Bytes);

        screen.Write(cancel);

        Assert.Equal((0L, 0L), (screen.Pictures.Bytes, all.Used));
        Assert.Equal(DotBytes, screen.Write(Dot).Pictures.Bytes);
    }

    [Fact]
    public void Ending_the_string_for_the_user_frees_the_picture()
    {
        var screen = new TestScreen().Write("\eP;1q~");
        Assert.NotEqual(0, screen.Pictures.Bytes);

        screen.Interpreter.ShowOutput();

        Assert.Equal(0, screen.Pictures.Bytes);
    }

    /// <summary>The cells of the oldest keep its number, but there is no picture of that number.</summary>
    [Theory]
    [InlineData(3 * DotBytes, 4096)]
    [InlineData(4 * DotBytes - 1, 4096)]
    [InlineData(1 << 20, 3)]
    public void At_a_limit_the_oldest_picture_goes(long bytes, int count)
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(b, null, bytes, count));
        for (var i = 1; i <= 5; i++)
        {
            screen.Write($"\e[1;{i}H{Dot}");
        }

        Assert.Equal([3u, 4u, 5u], screen.Pictures.Pictures.Select(picture => picture.Number));
        Assert.Equal("0:0-0=1[0,0],1-1=2[0,0],2-2=3[0,0],3-3=4[0,0],4-4=5[0,0]", screen.Places);
        Assert.Null(screen.Pictures.Find(2));
        screen.Check();
        // The text stays, and what is left of the old ones does no harm.
        screen.Write("\e[2;1Htext\e[9S\e[3J\e[2J").Check();
        Assert.Equal((0, 0L), (screen.Pictures.Count, screen.Pictures.Bytes));
    }

    /// <summary>A picture that is gone makes room, so that one that shows does not go for it.</summary>
    [Fact]
    public void Pictures_that_nothing_shows_do_not_count()
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(b, null, 1 << 20, 2));

        screen.Write(string.Concat(Enumerable.Repeat(Dot, 50).Prepend(Dot + "\e[B")));

        Assert.Equal([1u, 51u], screen.Pictures.Pictures.Select(picture => picture.Number));
    }

    [Fact]
    public void The_memory_for_older_pictures_goes_to_the_one_being_decoded()
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(b, null, 3 * DotBytes));
        screen.Write($"\e[1;1H{Dot}\e[1;2H{Dot}\e[1;3H{Dot}\e[1;4H");
        Assert.Equal(3, screen.Pictures.Count);

        screen.Write("\eP;1q!64~");
        Assert.Equal([2u, 3u], screen.Pictures.Pictures.Select(picture => picture.Number));
        screen.Write("~");
        Assert.Equal([3u], screen.Pictures.Pictures.Select(picture => picture.Number));
        screen.Write("\e\\").Check();

        Assert.Equal([3u, 4u], screen.Pictures.Pictures.Select(picture => picture.Number));
    }

    /// <summary>A picture that needs more than there is shows as an empty frame of its size.</summary>
    [Fact]
    public void Without_memory_only_the_frame_shows()
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(b, null, Tile + 8));

        screen.Write("ab\r\n\e[41mabcdefghijkl\r\eP;1q!65~------~\e\\");

        Assert.Equal("1:0-6=1[0,0] 2:0-6=1[0,1] 3:0-6=1[0,2]", screen.Places);
        Assert.Equal("ab|       hijkl||", screen.Text[..^1]);
        Assert.Equal((0, 0L), (screen.Pictures.Count, screen.Pictures.Bytes));
        Assert.Equal((4, 1), screen.Cursor);
        screen.Check();
        // Colors count too.
        var colors = string.Concat(Enumerable.Range(0, 9).Select(i => $"#1;2;{i};0;0@"));
        screen.Write($"\e[2J\e[H\eP;1q{colors}\e\\");
        Assert.Equal(("0:0-0=2[0,0]", 0L), (screen.Places, screen.Pictures.Bytes));
    }

    [Fact]
    public void After_the_last_number_no_picture_shows_until_a_reset()
    {
        var screen = new TestScreen(20, 5, store: b => new PictureStore(b, lastNumber: 2));
        screen.Write($"\e[1;1H{Dot}\e[1;2H{Dot}\e[1;3H{Dot}");
        Assert.Equal("0:0-0=1[0,0],1-1=2[0,0]", screen.Places);
        Assert.Equal((2, 2L * DotBytes), (screen.Pictures.Count, screen.Pictures.Bytes));

        screen.Write("\ec" + Dot);

        Assert.Equal("0:0-0=1[0,0]", screen.Places);
        Assert.Equal(1, screen.Pictures.Count);
    }

    /// <summary>
    /// 8 pages of 256 KB. Pictures take the memory of old rows, at most their own limit, and text gets it
    /// back when they are gone.
    /// </summary>
    [Fact]
    public void Text_and_pictures_share_their_memory()
    {
        const int Pages = 8;
        var pool = new PagePool(Pages);
        var screen = new TestScreen(200, 30, int.MaxValue, pool: pool, store: b => new PictureStore(
            b,
            null,
            4 * Page.Bytes
        ));
        var lines = string.Concat(Enumerable.Repeat(new string('x', 190) + "\r\n", 500));
        for (var i = 0; i < 40; i++)
        {
            screen.Write(lines);
        }
        Assert.Equal(Pages - 1, pool.Count);
        var kept = screen.Rows.Live - screen.Rows.First;

        for (var i = 0; i < 9; i++)
        {
            // 21 tiles each.
            screen.Write($"\e[{i % 9 * 3 + 1};1H\eP;1q!1300~\e\\");
            Assert.InRange(
                pool.Count * (long)Page.Bytes + screen.Pictures.Bytes,
                0,
                Pages * (long)Page.Bytes
            );
        }
        screen.Check();
        Assert.Equal(6, screen.Pictures.Count);
        Assert.Equal(Pages - 4, pool.Count);
        Assert.InRange(screen.Rows.Live - screen.Rows.First, kept * 3 / 8, kept * 5 / 8);
        // Text does not push out pictures that show.
        screen.Write("\e[30;1H");
        screen.Write(lines[..(192 * 2)]);
        Assert.NotEqual(0, screen.Pictures.Count);

        for (var i = 0; i < 40; i++)
        {
            screen.Write(lines);
            Assert.InRange(
                pool.Count * (long)Page.Bytes + screen.Pictures.Bytes,
                0,
                Pages * (long)Page.Bytes
            );
        }
        Assert.Equal((0, Pages - 1), (screen.Pictures.Count, pool.Count));
    }

    /// <summary>A picture never takes the last page, so the newest rows stay.</summary>
    [Fact]
    public void A_small_limit_leaves_a_page_for_text()
    {
        var pool = new PagePool(2);
        var screen = new TestScreen(20, 5, 1000, pool: pool);
        screen.Write("a\r\nb\r\n\e[5S");

        screen.Write(
            "\e[H\eP;1q" + string.Concat(Enumerable.Repeat("!200~----------", 40)) + "\e\\"
        );

        Assert.Equal(1, pool.Count);
        Assert.Equal(["a", "b"], screen.Kept[..2]);
        screen.Check();
        Assert.Contains("x", screen.Write("\r\nx\r\n\e[9S").Kept);
    }

    [Fact]
    public void All_terminals_share_a_limit()
    {
        var all = new PictureBudget(5 * DotBytes);
        TestScreen[] screens =
        [
            .. Enumerable
                .Range(0, 3)
                .Select(_ => new TestScreen(store: b => new PictureStore(b, all))),
        ];
        for (var i = 1; i <= 2; i++)
        {
            foreach (var screen in screens[..2])
            {
                screen.Write($"\e[1;{i}H{Dot}");
            }
        }
        screens[2].Write(Dot);
        Assert.Equal(5 * DotBytes, all.Used);

        // Its own older picture makes room.
        screens[2].Write("\e[1;2H" + Dot);
        Assert.Equal([2u], screens[2].Pictures.Pictures.Select(picture => picture.Number));
        // Another terminal's does not.
        screens[2].Write("\e[1;3H\eP;1q!65~\e\\").Check();
        Assert.Equal(0, screens[2].Pictures.Count);
        Assert.Equal("0:0-0=1[0,0],1-1=2[0,0],2-8=3[0,0]", screens[2].Places);
        Assert.All(screens[..2], screen => Assert.Equal(2, screen.Pictures.Count));

        screens[0].Pictures.Close();
        Assert.Equal(2 * DotBytes, all.Used);
        screens[2].Write("\e[1;3H\eP;1q!65~\e\\");
        Assert.Equal(1, screens[2].Pictures.Count);
        // A closed one takes nothing again.
        screens[0].Write(Dot).Check();
        Assert.Equal((0, 0L), (screens[0].Pictures.Count, screens[0].Pictures.Bytes));
        Assert.Equal(2 * DotBytes + 2 * Tile + 8, all.Used);
    }

    [Fact]
    public void Closing_a_terminal_gives_its_memory_back()
    {
        var all = new PictureBudget();
        var events = new TestScreen();
        var size = new TerminalSize(20, 5);
        using (
            var emulator = new EngineEmulator(size, 9, TestTerminal.Colors, events, pictures: all)
        )
        {
            foreach (var output in new[] { Dot, "\e[9S", Dot, "\eP;1q~" })
            {
                emulator.Write(Encoding.UTF8.GetBytes(output));
            }
            Assert.Equal(2 * DotBytes + Tile + 8, all.Used);
        }

        Assert.Equal(0, all.Used);
    }

    /// <summary>The counter is exact when many threads use it.</summary>
    [Fact]
    public void The_shared_limit_holds_across_threads()
    {
        var all = new PictureBudget(1000);
        var highest = 0L;
        Parallel.For(
            0,
            64,
            new ParallelOptions { CancellationToken = TestContext.Current.CancellationToken },
            _ =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    if (all.TryTake(300))
                    {
                        InterlockedMax(ref highest, all.Used);
                        all.Give(300);
                    }
                }
            }
        );

        Assert.Equal(0, all.Used);
        Assert.InRange(highest, 300, 900);
        Assert.True(all.TryTake(1000));
        Assert.False(all.TryTake(1));

        static void InterlockedMax(ref long target, long value)
        {
            for (var seen = Interlocked.Read(ref target); seen < value; )
            {
                var found = Interlocked.CompareExchange(ref target, value, seen);
                seen = found == seen ? value : found;
            }
        }
    }

    [Fact]
    public void The_limits_are_the_documented_ones()
    {
        Assert.Equal(64L << 20, PictureStore.MostBytes);
        Assert.Equal(4096, PictureStore.Most);
        Assert.Equal(256L << 20, PictureBudget.Most);
    }

    /// <summary>4,096 pictures of one cell on a screen that shows more.</summary>
    [Fact]
    public void A_terminal_has_at_most_4096_pictures()
    {
        var screen = new TestScreen(100, 50);
        for (var i = 0; i < 4100; i++)
        {
            screen.Write(Invariant($"\e[{i / 100 + 1};{i % 100 + 1}H\ePq\"1;1;9;9?\e\\"));
        }

        Assert.Equal(4096, screen.Pictures.Count);
        Assert.Equal(5u, screen.Pictures.Pictures.First().Number);
        screen.Check();
    }

    /// <summary>Pixels past the edge would take memory that nobody sees.</summary>
    [Fact]
    public void Pixels_past_the_edge_take_no_memory()
    {
        var screen = new TestScreen().Write("\e[1;20H\eP;1q!600~\e\\");

        Assert.Equal(DotBytes, screen.Pictures.Bytes);
        Assert.Equal(10, screen.Pictures.Find(1)!.Pixels.Width);
    }

    /// <summary>
    /// The scrollback has two pages and keeps a third one for later rows. That one goes for a picture
    /// first.
    /// </summary>
    [Fact]
    public void A_picture_takes_the_free_page_before_those_with_text()
    {
        var pool = new PagePool(4);
        var screen = new TestScreen(1000, 5, 300, pool: pool);
        screen.Write(string.Concat(Enumerable.Repeat(new string('x', 999) + "\r\n", 575)));
        Assert.Equal((3, 300), (pool.Count, screen.Kept.Count));

        // 50 tiles are between one page and two, so the two pages with text fit beside them.
        screen.Write("\e[H\eP;1q!1600~----------!1600~");

        Assert.InRange(screen.Pictures.Bytes, Page.Bytes + 1, 2 * Page.Bytes);
        Assert.Equal((2, 300), (pool.Count, screen.Kept.Count));
    }

    /// <summary>A list of pictures to look at again must not grow with every picture.</summary>
    [Fact]
    public void Placed_pictures_leave_nothing_behind()
    {
        var store = new PictureStore(new WorkBudget());
        var pixels = new DecodedPicture(1, 1, [], [0], 0, 0, 0);
        Assert.False(pixels.IsMissing);
        Place(2000);
        var one = Enumerable.Range(0, 5).Min(_ => Place(1));

        var many = Enumerable.Range(0, 3).Min(_ => Place(5000));

        Assert.InRange(many, 0, 5000 * one + 8000);
        Assert.Equal(0, store.Count);

        long Place(int count)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < count; i++)
            {
                store.Add(pixels, CellPixels.Standard);
                store.EndPlacing();
            }
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }
}
