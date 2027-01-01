using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What a new size keeps, stores and reads at most.</summary>
public sealed class ReflowBoundsTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void The_limits_of_the_scrollback_hold_after_a_resize(int most)
    {
        var screen = new TestScreen(10, 3, most).Write(
            string.Join("\r\n", Enumerable.Range(1, 20).Select(i => $"{i} {new string('x', 7)}"))
        );

        Assert.Equal(most, screen.Resize(4, 3).Kept.Count);
        Assert.Equal(most, screen.Resize(4, 1).Kept.Count);
        // Fewer rows hold the same text in a larger width. Without a scrollback, only a part is left.
        Assert.Equal(most / 3, screen.Resize(30, 1).Kept.Count);
        Assert.Equal(most == 0 ? "xx" : "20 xxxxxxx", screen.Text);
    }

    /// <summary>The limit on marks is one per row, not one for the whole text.</summary>
    [Fact]
    public void Every_row_has_its_own_room_for_marks()
    {
        const int Rows = RowText.MostMarks;
        var output = string.Concat(Enumerable.Repeat("abcde\u0301f\r\n", Rows));

        var screen = new TestScreen(10, 1, 2 * Rows).Write(output).Resize(5, 1);

        Assert.Equal(2 * Rows, screen.Kept.Count);
        Assert.Equal("abcde\u0301\\", screen.Kept[^2]);
    }

    /// <summary>Rows that fill the new width exactly count as one row each, no more.</summary>
    [Fact]
    public void As_many_rows_are_kept_as_there_is_room_for()
    {
        var screen = new TestScreen(10, 1, 50).Write(
            string.Concat(Enumerable.Range(1000, 99).Select(i => $"{i}abcdef\r\n"))
        );

        screen.Resize(5, 1);

        Assert.Equal(50, screen.Kept.Count);
        Assert.Equal("1074a\\", screen.Kept[0]);
    }

    /// <summary>The old and the new rows together stay within the pages of one terminal.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(1000)]
    public void A_full_scrollback_is_wrapped_within_its_pages(int columns)
    {
        const int Pages = 5;
        var pool = new PagePool(Pages);
        var screen = new TestScreen(100, 5, int.MaxValue, pool: pool);
        for (var i = 0; i < 20_000; i++)
        {
            screen.Write($"{i}{new string('x', 60)}\r\n");
        }
        Assert.Equal(Pages - 1, pool.Count);

        screen.Resize(columns, 5);

        Assert.InRange(pool.Count, 1, Pages);
        var text = string.Concat(screen.Kept.Append(screen.Text))
            .Replace("\\", "")
            .Replace("|", "");
        Assert.EndsWith($"19999{new string('x', 60)}", text, StringComparison.Ordinal);
        Assert.True(text.Length > (columns == 1 ? 40_000 : 150_000));
        Assert.StartsWith("o", screen.Write("\eco").Text, StringComparison.Ordinal);
        Assert.Equal(1, pool.Count);
    }

    /// <summary>
    /// The oldest rows of a long scrollback keep their width, so that a resize ends soon. They stay
    /// readable, never come onto the screen, and are wrapped once they are among the newest.
    /// </summary>
    [Fact]
    public void A_resize_wraps_only_as_much_as_its_work_allows()
    {
        var screen = new TestScreen(200, 5, int.MaxValue);
        var line = string.Concat(Enumerable.Repeat("\e[31mx\e[32my", 98));
        for (var i = 0; i < 6000; i++)
        {
            screen.Write($"{i:0000}{line}\r\n");
        }
        var (before, scrollback) = (screen.Kept, screen.Screen.Scrollback);
        var live = scrollback.End;

        screen.Resize(100, 5);

        scrollback = screen.Screen.Scrollback;
        var wrapped = scrollback.FirstOf(100);
        var old = (int)(wrapped - scrollback.First);
        Assert.InRange(old, 1, before.Count - 1);
        Assert.Equal(200, scrollback.PageOf(wrapped - 1).Columns);
        Assert.True(scrollback.First >= live);
        // About 1,000 words per old row, and the rows of a page more or less.
        Assert.InRange(before.Count - old, Resizer.MostWork / 1100, Resizer.MostWork / 900);
        var kept = screen.Kept;
        Assert.Equal(before[..old], kept[..old]);
        Assert.Equal(before[old][..100] + "\\", kept[old]);
        screen.View.ScrollTo(int.MaxValue);
        Assert.StartsWith(before[0] + "|" + before[1], screen.ViewText, StringComparison.Ordinal);

        screen.Write("\e[3J").Resize(100, 1000);
        Assert.Empty(screen.Kept);
    }

    [Fact]
    public void Rows_of_another_width_never_come_onto_the_screen()
    {
        var pool = new PagePool();
        var scrollback = new Scrollback(100, pool);
        var row = new Row(9);
        row.Write(0, "old"u8, default);
        scrollback.Append(row, new RowText());
        var interpreter = new OutputInterpreter(
            new TerminalSize(5, 2),
            scrollback,
            TestTerminal.Colors,
            new TestScreen(),
            new WorkBudget()
        );
        var screen = interpreter.Screen;
        interpreter.Write("a\nb"u8);

        interpreter.Resize(new TerminalSize(5, 7));

        Assert.Equal((0, 1), (screen.Scrollback.First, screen.Scrollback.End));
        Assert.Equal('a' | CellText.NarrowText, screen.Rows[0].TextAt(0));
        interpreter.Resize(new TerminalSize(9, 7));
        Assert.Equal(9, screen.Rows[0].Columns);
    }

    /// <summary>Each size starts with the pages the one before left, a spare one included.</summary>
    [Fact]
    public void A_full_scrollback_goes_through_many_sizes()
    {
        const int Pages = 5;
        var pool = new PagePool(Pages);
        var screen = new TestScreen(100, 5, int.MaxValue, pool: pool);
        for (var i = 0; i < 20_000; i++)
        {
            screen.Write($"{i}{new string('x', 60)}\r\n");
        }
        foreach (var columns in (int[])[1, 100, 2, 1000, 1, 1, 37, 3, 100, 1, 999])
        {
            screen.Resize(columns, 5).Write("e\u0301\u0302 \r\n").Check();
            Assert.InRange(pool.Count, 1, Pages);
        }
    }

    /// <summary>
    /// Every new row needs a copy of its link. At one column, 100,000 cells would take 800 MB.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(200)]
    public void Long_links_do_not_multiply_without_limit(int scrolled)
    {
        var screen = new TestScreen(1000, 100, int.MaxValue);
        var link = screen.Links.Add(Encoding.ASCII.GetBytes(new string('x', 8000)));
        for (var i = 0; i < 100 + scrolled; i++)
        {
            screen.Screen.Style = new CellStyle(0, 0, 0, link);
            screen.Write(new string('a', 1000));
        }

        screen.Resize(1, 100).Check();

        const int MostPages = (Reflow.MostLinkWords + Resizer.MostWork) / Page.Words;
        Assert.InRange(screen.Screen.Scrollback.Pool.Count, MostPages / 3, MostPages * 5 / 4);
        Assert.Equal(1, screen.Screen.Scrollback.PageOf(screen.Screen.Scrollback.End - 1).Columns);
        Assert.Equal(
            scrolled == 0 ? 1 : 1000,
            screen.Screen.Scrollback.PageOf(screen.Screen.Scrollback.First).Columns
        );
        Assert.StartsWith("a|a|a|", screen.Text, StringComparison.Ordinal);
    }

    private const int Most = Resizer.MostWork;

    /// <summary>
    /// A screen of the largest size with a style in each cell, cut to one that is one column
    /// narrower: the newest rows are wrapped, the others go to the scrollback as they are.
    /// </summary>
    [Theory]
    [InlineData(999, "\e[38;5;{0}ma", "a", 5 + 0.25)]
    [InlineData(999, "\e]8;;{0}\aa", "a", 5 + 16.25)]
    [InlineData(999, "e\u0301", "e", 16.25)]
    [InlineData(1, "\e[38;5;{0}ma", "a", 5 + 5 + 0.25)]
    [InlineData(999, "\e]8;;{0}@\aA", "a", 0.05 + 0.16 + 5 + 0.25)]
    public void A_resize_counts_the_rows_of_the_screen(
        int columns,
        string cell,
        string text,
        double workPerCell
    )
    {
        var screen = new TestScreen(1000, 1000, int.MaxValue);
        // A stands for 100 cells and @ for an address of 2,000 bytes.
        var step = cell.Contains('A') ? 100 : 1;
        cell = cell.Replace("A", new string('a', 100)).Replace("@", new string('x', 1997));
        for (var i = 0; i < 990_000; i += step)
        {
            screen.Write(Cell(cell, i / step));
        }
        screen.Write("\e[m\e]8;;\a\r\nlast");

        screen.Resize(columns, 1000).Check();

        var scrollback = screen.Screen.Scrollback;
        var old = (int)(Math.Min(scrollback.FirstOf(columns), scrollback.End) - scrollback.First);
        Assert.InRange(990 - old, Most / workPerCell / 1000 * 0.9, Most / workPerCell / 1000 * 1.1);
        Assert.Equal(1000, scrollback.PageOf(scrollback.First).Columns);
        // Old rows beyond the limit of the scrollback have no marks.
        var all = string.Concat(screen.Kept.Append(screen.Text))
            .Replace("\\", "")
            .Replace("|", "")
            .Replace("\u0301", "");
        Assert.Equal(990_000 * text.Length + "last".Length, all.Length);
        Assert.EndsWith(text + "last", all, StringComparison.Ordinal);
        Assert.Equal('X', screen.Write("X").Text.TrimEnd('|')[^1]);
    }

    /// <summary>The cursor can stand above the rows that are wrapped. It then goes to the first.</summary>
    [Fact]
    public void A_cursor_above_the_wrapped_rows_stays_on_the_screen()
    {
        var screen = new TestScreen(1000, 1000, int.MaxValue);
        screen.Write(
            string.Concat(Enumerable.Range(0, 999_999).Select(i => $"\e[38;5;{i % 256}ma"))
        );

        screen.Write("\e[1;501H\e7").Resize(500, 1000).Check();

        Assert.Equal(
            (1, 500, false),
            (screen.Cursor.Item1, screen.Cursor.Item2, screen.Screen.PendingWrap)
        );
        Assert.StartsWith("aaa", screen.Text, StringComparison.Ordinal);
        Assert.Equal((1, 500), screen.Write("\e[5;5H\e8").Cursor);
    }

    /// <summary>A usual screen keeps all, also with a color and a link of its own in each cell.</summary>
    [Fact]
    public void A_usual_screen_is_wrapped_whole()
    {
        const string Look = "\e[38;5;{0}m\e]8;;http://host/a/file/{0}\ae\u0301";
        var screen = new TestScreen(200, 60, 1000);
        screen.Write(string.Concat(Enumerable.Range(0, 11_999).Select(i => Cell(Look, i))));

        screen.Resize(100, 60).Resize(101, 120).Check();

        Assert.Equal(0, screen.Screen.Scrollback.End - screen.Screen.Scrollback.First);
        var rows = Enumerable.Range(0, 118).Select(line => screen.Screen.Rows[line]).ToList();
        Assert.All(rows, row =>
            Assert.All(row.Style.ToArray(), style => Assert.NotEqual(0u, style.Link))
        );
        Assert.All(rows, row =>
            Assert.All(row.Text.ToArray(), text => Assert.NotEqual(0u, text & CellText.Cluster))
        );
    }

    /// <summary>
    /// Rows that come back from the scrollback, or that a new height stores and reads again, keep
    /// their marks and links up to the same limit. The newest rows go first.
    /// </summary>
    [Theory]
    [InlineData(2, "\e]8;;{0}\aa", 9_000, 23_000)]
    [InlineData(1000, "\e]8;;{0}\aa", 9_000, 23_000)]
    [InlineData(2, "e\u0301", 2_900, 3_100)]
    [InlineData(1000, "e\u0301", 16_000, 17_000)]
    public void A_new_height_keeps_the_marks_and_links_of_the_newest_rows(
        int before,
        string cell,
        int least,
        int most
    )
    {
        var screen = new TestScreen(1000, before, int.MaxValue);
        for (var i = 0; i < 999_999; i++)
        {
            screen.Write(Cell(cell, i));
        }

        screen.Resize(1000, before == 2 ? 1000 : 999).Resize(1000, 1000).Check();

        var full = Enumerable
            .Range(0, 999)
            .Select(line =>
                (screen.Screen.Rows[line].TextAt(0) & CellText.Cluster) != 0
                || screen.Screen.Rows[line].StyleAt(0).Link != 0
            )
            .ToList();
        Assert.InRange(999 - full.IndexOf(true), Most / most, Most / least);
        Assert.DoesNotContain(false, full[full.IndexOf(true)..]);
        Assert.Equal(
            999_999,
            screen.Text.Replace("|", "").Replace("\u0301", "").Count(c => c is 'a' or 'e')
        );
    }

    /// <summary>Rows that keep their width lose marks and links as those that scroll out do.</summary>
    [Fact]
    public void Rows_that_keep_their_width_are_stored_within_a_limit()
    {
        var screen = new TestScreen(1000, 1000, int.MaxValue);
        for (var i = 0; i < 999_999; i++)
        {
            screen.Write(Cell("\e]8;;{0}\aa", i));
        }

        screen.Resize(999, 1000);

        var (view, scrollback) = (new RowView(), screen.Screen.Scrollback);
        var linked = Enumerable.Range(0, 600).Select(HasLinks).ToList();
        Assert.InRange(linked.IndexOf(false), Most / 25_000, Most / 20_000);
        Assert.DoesNotContain(true, linked[linked.IndexOf(false)..]);

        bool HasLinks(int row)
        {
            view.Show(scrollback.PageOf(scrollback.First + row), scrollback.First + row);
            return view.Text is RowText { Links: > 0 };
        }
    }

    private static string Cell(string format, int number) =>
        string.Format(CultureInfo.InvariantCulture, format, number % 256);

    [Fact]
    public void A_link_that_comes_back_is_added_once_per_row()
    {
        var screen = new TestScreen(1000, 2);
        var links = screen.Links;
        var (one, two) = (links.Add("one"u8), links.Add("two"u8));
        for (var i = 0; i < 1000; i++)
        {
            screen.Screen.Style = new CellStyle(0, 0, 0, i % 2 == 0 ? one : two);
            screen.Write("a");
        }
        screen.Screen.Style = default;
        screen.Write("\r\nb\r\nc");
        var added = links.Lookups;

        screen.Resize(1000, 3);

        Assert.Equal(added + 2, links.Lookups);
        Assert.Equal("one"u8, links.Read(screen.Screen.Rows[0].StyleAt(998).Link));
        Assert.Equal("two"u8, links.Read(screen.Screen.Rows[0].StyleAt(999).Link));
    }

    /// <summary>One line over the whole scrollback is wrapped like any other.</summary>
    [Fact]
    public void An_endless_line_is_wrapped()
    {
        var screen = new TestScreen(50, 5, 1000).Write(
            string.Concat(Enumerable.Range(0, 20_000).Select(i => $"{i},"))
        );

        screen.Resize(7, 5);

        Assert.Equal(1000, screen.Kept.Count);
        Assert.EndsWith(
            "19998,19999,",
            string.Concat(screen.Kept.Append(screen.Text)).Replace("\\", "").Replace("|", ""),
            StringComparison.Ordinal
        );
    }

    /// <summary>
    /// Rows come back from the scrollback with more marks than the table has room for: the clusters
    /// on the screen stay, and unused ones make room first.
    /// </summary>
    [Fact]
    public void Marks_come_back_from_the_scrollback()
    {
        var screen = new TestScreen(1000, 1, 1000);
        for (var i = 0; i < 100_000; i++)
        {
            screen.Write($"{(char)(0x4E00 + i / 100)}{(char)(0x300 + i % 100)}");
        }
        var before = screen.Kept;

        screen.Resize(1000, 10);
        Assert.Equal(before[^9..].Select(row => row[..^1]), screen.Text.Split('|')[..9]);
        Assert.InRange(screen.Screen.Clusters.Count, 5000, 5000);

        screen.Resize(1000, 200);
        screen.Check();
        Assert.Equal(Clusters.Capacity, screen.Screen.Clusters.Count);
        Assert.EndsWith("\u0363_", screen.Text, StringComparison.Ordinal);
        Assert.StartsWith("一_一_", screen.Text, StringComparison.Ordinal);
    }
}
