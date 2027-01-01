using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The marks of frames, and how they follow the text.</summary>
public sealed class SearchMarksTests : SearchJobCase
{
    /// <summary>The marks of an earlier search come back after the next one began.</summary>
    [Fact]
    public void Marks_of_an_earlier_search_are_dropped()
    {
        using var terminal = Create(rows: 1);
        terminal.Write("a b");
        Start(terminal, "a");
        _ = terminal.Frame;
        var job = terminal.Emulator.TakeSearchJob()!;

        Start(terminal, "b");
        Return(terminal, job);

        Assert.Equal("..........", TestTerminal.Matches(terminal.Frame));
        Assert.Equal("..b.......", terminal.Matches());
    }

    [Fact]
    public void A_frame_shows_at_once_and_the_marks_follow()
    {
        using var terminal = Create(rows: 1);
        terminal.Write("a b a");
        Start(terminal, "a");

        Assert.Equal("..........", TestTerminal.Matches(terminal.Frame));
        var job = terminal.Emulator.TakeSearchJob()!;
        // Another frame of the same text is no reason to look again.
        Assert.Equal("..........", TestTerminal.Matches(terminal.Frame));
        Return(terminal, job);
        Assert.Null(terminal.Emulator.TakeSearchJob());
        Assert.Equal("a...a.....", TestTerminal.Matches(terminal.Frame));
        Assert.Null(terminal.Emulator.TakeSearchJob());
    }

    /// <summary>
    /// A line stays marked in every frame while output moves it up, and a new one gets its marks from
    /// the next job.
    /// </summary>
    [Fact]
    public void Marks_do_not_flicker_while_output_scrolls()
    {
        using var terminal = Create(columns: 5, rows: 4);
        Start(terminal, "a");
        for (var line = 0; line < 50; line++)
        {
            terminal.Write($"a{line}\r\n");
            var shown = TestTerminal.Matches(terminal.Frame).Split('|');
            Assert.All(shown[..^2], row => Assert.Equal(line < 3 ? row : "a....", row));
            Assert.Equal(".....", shown[Math.Min(line, 2)]);

            // Output goes on before the marks are there.
            var job = terminal.Emulator.TakeSearchJob()!;
            terminal.Write("a");
            Return(terminal, job);
            terminal.Write("\r");
        }
    }

    /// <summary>
    /// Each frame shows other text than the one before. The caller leaves the output until the job is
    /// back, as the contract says.
    /// </summary>
    [Fact]
    public void Endless_output_does_not_starve_the_marks()
    {
        using var terminal = Create(columns: 6, rows: 3);
        Start(terminal, "a");
        for (var line = 0; line < 60; line += 3)
        {
            terminal.Write($"\r\na{line}\r\na{line + 1}\r\na{line + 2}");
            Assert.DoesNotContain('a', TestTerminal.Matches(terminal.Frame));
            terminal.DoJob();
            Assert.Equal("a.....|a.....|a.....", TestTerminal.Matches(terminal.Frame));
        }
    }

    /// <summary>Marks and the search for a match take turns, so none waits for the other's end.</summary>
    [Fact]
    public void Marks_and_a_search_take_turns()
    {
        using var terminal = Create(columns: 6, rows: 3);
        terminal.Write($"x\r\n{Lines(20)}");
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);
        List<bool> kinds = [];
        for (var i = 0; i < 8; i++)
        {
            terminal.Write($"\r\nx{i}");
            _ = terminal.Frame;
            var job = TakePart(terminal);
            kinds.Add(job is MarkJob);
            Return(terminal, job);
        }

        Assert.Equal([true, false, true, false, true, false, true, false], kinds);
    }

    [Fact]
    public void A_mark_is_never_on_text_that_changed_while_the_job_ran()
    {
        using var terminal = Create(rows: 2);
        terminal.Write("ab\r\nab");
        Start(terminal, "b");
        _ = terminal.Frame;
        var job = terminal.Emulator.TakeSearchJob()!;

        terminal.Write("\e[1;1Hba");
        Return(terminal, job);

        Assert.Equal("..........|.b........", TestTerminal.Matches(terminal.Frame));
        Assert.Equal("b.........|.b........", terminal.Matches());
    }

    /// <summary>
    /// Two blanks and a hidden wide character are the same text in another number of cells. Of one
    /// blank in the wide character the match takes both cells.
    /// </summary>
    [Fact]
    public void Matches_are_not_taken_from_the_same_text_in_other_cells()
    {
        using var terminal = Create(rows: 2);
        terminal.Write("a  b\r\na\e[8m漢\e[mb");
        Start(terminal, "a ");

        Assert.Equal("a_........|a__.......", terminal.Matches());
    }

    /// <summary>Endless output must not take endless memory.</summary>
    [Fact]
    public void Text_that_does_not_show_is_forgotten()
    {
        var terminal = new TestScreen(1000, 100);
        var parts = new LineParts(terminal.Rows, terminal.Screen);
        var search = new TextSearch(terminal.Screen, new Viewport(terminal.Screen), parts, Clock);
        var marks = new SearchMarks(terminal.Screen, search, parts, Clock);
        SearchQuery.Create(new TerminalSearch("a"), out var query);
        search.Start(query);
        var cells = new TerminalCell[100_000];
        for (var screen = 0; screen < 30; screen++)
        {
            terminal.Write(
                string.Concat(Enumerable.Range(0, 100).Select(row => Line(screen, row)))
            );
            marks.Mark(cells, terminal.Rows.Live);
            var job = marks.Take()!;
            job.Run(CancellationToken.None);
            marks.Return(job);
            Array.Clear(cells);
            marks.Mark(cells, terminal.Rows.Live);

            Assert.Equal(99_000, cells.Count(cell => cell.Style == TerminalStyle.Match));
            Assert.InRange(marks.Kept, 99_000, SearchMarks.ManyKept);
        }
        marks.Clear();
        Assert.Equal(0, marks.Kept);

        static string Line(int screen, int row) => $"\r\n{screen:00}{row:00}{new string('a', 990)}";
    }

    /// <summary>
    /// A slow line has no marks, and nobody looks at it again. The others get theirs.
    /// </summary>
    [Fact]
    public void One_slow_line_does_not_end_the_marks()
    {
        using var terminal = Create(columns: 40, rows: 3, longestLook: SearchQuery.Longest);
        terminal.Write($"k:\r\n{new string('a', 30)}\r\nl:");
        Start(terminal, @"(\w+\s?)+:", isPattern: true);

        var rows = terminal.Matches().Split('|');

        Assert.Equal(["k:", "", "l:"], rows.Select(row => row.TrimEnd('.')));
        Assert.Null(terminal.Emulator.TakeSearchJob());

        // The user can try again, because a busy computer can make any pattern slow.
        Assert.Equal(SearchStatus.Found, terminal.Find());
        _ = terminal.Frame;
        Assert.Equal(1, (terminal.Emulator.TakeSearchJob() as MarkJob)?.Parts.Count);
    }

    [Fact]
    public void After_some_slow_jobs_only_known_text_is_marked_until_the_next_search()
    {
        using var terminal = Create(columns: 40, rows: 2, longestLook: SearchQuery.Longest);
        Start(terminal, @"(\w+\s?)+:", isPattern: true);
        terminal.Write("k:\r\n");
        Assert.StartsWith("k:", terminal.Matches(), StringComparison.Ordinal);
        for (var line = 0; line < SearchMarks.MostSlow; line++)
        {
            terminal.Write($"\r{new string('a', 30)}{line}");
            Assert.StartsWith("k:", terminal.Matches(), StringComparison.Ordinal);
        }

        terminal.Write("\r\e[Kl:");
        Assert.DoesNotContain('l', terminal.Matches());
        Assert.StartsWith("k:", terminal.Matches(), StringComparison.Ordinal);

        Assert.Equal(SearchStatus.Found, terminal.Find());
        Assert.Contains("l:", terminal.Matches(), StringComparison.Ordinal);
    }

    /// <summary>A match in a cell with marks takes all of it, an empty one takes none.</summary>
    [Theory]
    [InlineData("x|\u0301")]
    [InlineData("\u0301|z*")]
    [InlineData("\u0302|z*")]
    public void A_cell_with_marks_is_visited_once(string pattern)
    {
        using var terminal = Create(rows: 1);
        terminal.Write("x\u0301\u0302-x\u0301\u0302");
        Start(terminal, pattern, isPattern: true);

        Assert.Equal(SearchStatus.Found, terminal.Find());
        Assert.Equal([0], ReferenceSearch.Marked(terminal, TerminalStyle.CurrentMatch));
        Assert.Equal(SearchStatus.Found, terminal.Find());
        Assert.Equal([2], ReferenceSearch.Marked(terminal, TerminalStyle.CurrentMatch));
        Assert.Equal(SearchStatus.FoundPastEnd, terminal.Find());
    }

    [Fact]
    public void No_cell_is_in_two_matches()
    {
        using var terminal = Create(rows: 1);
        terminal.Write("x\u0301-x\u0301-");
        Start(terminal, "x|\u0301-", isPattern: true);

        Assert.Equal([0, 2], ReferenceSearch.Marked(terminal, TerminalStyle.Match));
    }
}
