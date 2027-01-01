using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Row numbers, limits and removal of the rows above the screen.</summary>
public sealed class ScrollbackRowsTests
{
    private static string Numbers(int from, int to) =>
        string.Join("\r\n", Enumerable.Range(from, to - from + 1));

    [Fact]
    public void A_row_keeps_its_number_until_it_is_dropped()
    {
        var screen = new TestScreen(10, 3, scrollback: 50).Write("0");
        for (var i = 1; i < 500; i++)
        {
            screen.Write($"\r\n{i}");

            Assert.Equal(Math.Max(0, i - 2), screen.Rows.Live);
            Assert.Equal(Math.Max(0, i - 52), screen.Rows.First);
            Assert.Equal(screen.Rows.Live + 3, screen.Rows.End);
            var view = new RowView();
            for (var number = screen.Rows.First; number <= i; number++)
            {
                screen.Rows.Read(number, view);
                Assert.Equal($"{number}", screen.Show(view.Cells, view.Text));
            }
        }
    }

    /// <summary>The offsets from the end and the rows from the front meet, but do not overlap.</summary>
    [Fact]
    public void A_page_takes_rows_up_to_its_offsets()
    {
        var page = new Page();
        page.Reset(5, 10);
        Assert.True(page.TryAdd(new uint[Page.Words - 4]));

        Assert.False(page.TryAdd(new uint[3]));
        Assert.True(page.TryAdd([1, 2]));

        Assert.Equal((5, 7), (page.First, page.End));
        Assert.Equal((Page.Words - 4, 2), (page.Length(5), page.Length(6)));
        Assert.Equal([1u, 2u], page[6].ToArray());
    }

    /// <summary>A number names another row after the alternate screen scrolled, as on the main one.</summary>
    [Fact]
    public void Rows_of_the_alternate_screen_have_rising_numbers()
    {
        var screen = new TestScreen(10, 3).Write("\e[?1049h\e[H" + Numbers(1, 3));
        var live = screen.Rows.Live;

        screen.Write("\r\n4\r\n5");

        Assert.Equal((live + 2, live + 2), (screen.Rows.First, screen.Rows.Live));
    }

    [Fact]
    public void A_returned_page_can_be_rented_at_the_limit()
    {
        var pool = new PagePool(2);
        var (first, second) = (pool.Rent(hasPages: false), pool.Rent(hasPages: false));
        Assert.NotNull(first);
        Assert.Null(pool.Rent(hasPages: false));

        pool.Return(second!);

        Assert.Null(pool.Rent(hasPages: true));
        Assert.Same(second, pool.Rent(hasPages: false));
        Assert.Equal(2, pool.Count);
    }

    /// <summary>
    /// One sequence can store 1,000 rows. After the limit they keep text and colors, and the next
    /// call stores marks and links again.
    /// </summary>
    [Fact]
    public void One_call_stores_marks_and_links_up_to_its_limit()
    {
        var screen = new TestScreen(1000, 1000, scrollback: 2000);
        var link = screen.Links.Add(Encoding.ASCII.GetBytes(new string('x', 8000)));
        screen.Screen.Style = new CellStyle(0, 5, 0, link);
        for (var line = 0; line < 1000; line++)
        {
            screen.Write("e\u0301" + new string('a', 999));
        }

        screen.Write("\e[999S\e[S");

        var (view, scrollback) = (new RowView(), screen.Screen.Scrollback);
        var full = Enumerable.Range(0, 1000).Select(IsFull).ToList();
        Assert.InRange(full.IndexOf(false), Grid.MostWork / 4200, Grid.MostWork / 4000);
        Assert.Equal(999, full.LastIndexOf(false) + 1);
        Assert.DoesNotContain(true, full[full.IndexOf(false)..999]);

        bool IsFull(int number)
        {
            view.Show(scrollback.PageOf(number), number);
            var style = view.Cells.StyleAt(500);
            Assert.Equal(5u, style.Background);
            var text = screen.Show(view.Cells, view.Text);
            Assert.Equal(style.Link != 0 ? "e\u0301aa" : "eaa", text[..(style.Link != 0 ? 4 : 3)]);
            return style.Link != 0;
        }
    }

    [Fact]
    public void Without_scrollback_no_page_is_used()
    {
        var pool = new PagePool();
        var screen = new TestScreen(10, 2, scrollback: 0, pool: pool).Write(Numbers(1, 9));

        Assert.Equal((0, 7L, 7L), (pool.Count, screen.Rows.First, screen.Rows.Live));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(1000)]
    public void The_scrollback_holds_the_rows_asked_for(int most)
    {
        var screen = new TestScreen(10, 2, scrollback: most).Write(Numbers(1, most + 1));
        Assert.Equal(most - 1, screen.Kept.Count);

        screen.Write("\r\nx");
        Assert.Equal((most, "1"), (screen.Kept.Count, screen.Kept[0]));

        screen.Write("\r\ny");
        Assert.Equal((most, "2"), (screen.Kept.Count, screen.Kept[0]));
    }

    [Fact]
    public void A_number_outside_the_scrollback_is_refused()
    {
        var scrollback = new TestScreen(10, 1, scrollback: 3)
            .Write(Numbers(1, 9))
            .Screen.Scrollback;

        Assert.Equal((5, 8), (scrollback.First, scrollback.End));
        Assert.Throws<ArgumentOutOfRangeException>(() => scrollback.PageOf(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => scrollback.PageOf(8));
    }

    /// <summary>Rows of many sizes over many pages, so that the ends of pages are met.</summary>
    [Fact]
    public void Full_pages_go_with_their_rows_and_the_newest_rows_stay()
    {
        const int Pages = 4;
        var pool = new PagePool(Pages);
        var screen = new TestScreen(1000, 1, scrollback: int.MaxValue, pool: pool);
        var rows = new List<string>();
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var i = 0; i < 4000; i++)
        {
            var row = $"{i} {new string((char)('a' + i % 26), random.Next(990))}";
            var isWide = random.Next(3) == 0;
            rows.Add(isWide ? row[..Math.Min(row.Length, 400)] + "\u0416" : row.TrimEnd());
            screen.Write(rows[^1] + "\r\n");
            Assert.InRange(pool.Count, 0, Pages);
        }

        var kept = screen.Kept;
        Assert.Equal(rows[^kept.Count..], kept);
        Assert.Equal(4000, screen.Screen.Scrollback.End);
        // All pages but the last and the one just begun are full of the newest rows.
        var words = kept.Sum(row => row.Any(c => c > 255) ? row.Length : row.Length / 4);
        Assert.InRange(words, (Pages - 2) * (Page.Words - 1000) * 9 / 10, Pages * Page.Words);
    }

    [Fact]
    public void Clearing_removes_the_rows_above_the_screen_only()
    {
        var pool = new PagePool();
        var screen = new TestScreen(5, 2, pool: pool).Write("abcdefghijkl\r\n");
        Assert.Equal(["abcde\\", "fghij\\"], screen.Kept);

        screen.Write("\e[3J");

        Assert.Empty(screen.Kept);
        Assert.Equal(("kl|", (2, 1)), (screen.Text, screen.Cursor));
        Assert.Equal(["kl"], screen.Write("\r\n").Kept);
        Assert.Equal(1, pool.Count);
    }

    [Fact]
    public void Clearing_again_and_again_uses_one_page()
    {
        var pool = new PagePool();
        var screen = new TestScreen(5, 1, pool: pool);
        for (var i = 0; i < 1000; i++)
        {
            screen.Write("a\n\e[3J");
        }
        Assert.Equal((1, 1000), (pool.Count, screen.Screen.Scrollback.End));
    }

    [Fact]
    public void A_full_reset_clears_the_scrollback() =>
        Assert.Empty(new TestScreen(5, 1).Write("a\r\nb\r\nc\ec").Kept);

    /// <summary>
    /// The last row above the screen goes on in the first one until that shows something else.
    /// </summary>
    [Theory]
    [InlineData("", true)]
    [InlineData("\e[Hx", true)]
    [InlineData("\e[H\e[2P", true)]
    [InlineData("\e[H\e[1K", true)]
    [InlineData("\e[2;1H\e[M", true)]
    [InlineData("\e[2;1H\n", true)]
    [InlineData("\e[H\e[K", false)]
    [InlineData("\e[H\e[2K", false)]
    [InlineData("\e[H\e[J", false)]
    [InlineData("\e[2J", false)]
    [InlineData("\e[H\e[M", true)]
    [InlineData("\e[H\e[L", false)]
    [InlineData("\e[H\eM", false)]
    [InlineData("\e[T", false)]
    [InlineData("\e#8", false)]
    [InlineData("\e[?69h\e[2;3s\e[S", false)]
    [InlineData("\e[?69h\e[2;3s\e[T", false)]
    [InlineData("\e[?47h\e[2J\e[H\e[M\n\n\n\e[?47l", true)]
    public void The_newest_kept_row_ends_when_the_first_one_changes(string output, bool wrapped)
    {
        var screen = new TestScreen(4, 2).Write("abcdefghi" + output);

        Assert.StartsWith(wrapped ? "abcd\\" : "abcd", screen.Kept[0], StringComparison.Ordinal);
        Assert.Equal(wrapped, screen.Kept[0].EndsWith('\\'));
    }

    [Fact]
    public void Storing_rows_counts_as_work()
    {
        var plain = new TestScreen(100, 10);
        plain.Write(string.Concat(Enumerable.Repeat("x", 1000)));
        plain.WriteOnce("\e[10S"u8);
        var styled = new TestScreen(100, 10);
        styled.Write(string.Concat(Enumerable.Repeat("\e[31mx\e[m\u0416", 500)));
        styled.WriteOnce("\e[10S"u8);

        // Blank cells that a scroll between margins stored are read too.
        var blank = new TestScreen(100, 10).Write("\e[?69h\e[2;99s\e[S\e[?69l");
        blank.WriteOnce("\e[10S"u8);

        // So are those of DECALN, which are not stored before.
        var aligned = new TestScreen(100, 10).Write("\e#8");
        aligned.WriteOnce("\e[10S"u8);

        Assert.InRange(blank.Budget.Done, 1300, 1500);
        Assert.InRange(aligned.Budget.Done, 1600, 1800);
        Assert.InRange(plain.Budget.Done, 1500, 1800);
        Assert.InRange(styled.Budget.Done, 7350, 7500);
    }
}
