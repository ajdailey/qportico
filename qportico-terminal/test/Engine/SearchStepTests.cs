using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The search for a match, job by job, while the text changes.</summary>
public sealed class SearchStepTests : SearchJobCase
{
    [Fact]
    public void Copying_ends_when_its_time_is_over_and_the_next_job_goes_on()
    {
        using var terminal = Create();
        terminal.Write($"x\r\n{Lines(20)}");
        Start(terminal, "x");

        _ = terminal.MarkedFrame;

        // The view shows row 20 and an empty one, above it are 20 rows.
        Find(terminal, SearchDirection.Previous);
        var steps = 0;
        for (var status = SearchStatus.Searching; status == SearchStatus.Searching; steps++)
        {
            Assert.DoesNotContain(terminal.Frame.Cells.ToArray(), cell =>
                cell.Style.HasFlag(TerminalStyle.CurrentMatch)
            );
            status = Step(terminal);
        }

        Assert.Equal(22, steps);
        Assert.Equal(20, terminal.Frame.ScrollOffset);
    }

    [Fact]
    public void A_job_has_many_lines_but_a_limited_number_of_characters()
    {
        using var terminal = Create(columns: 1000, rows: 10);
        terminal.Write(string.Concat(Enumerable.Repeat(new string('a', 900) + "\r\n", 400)));
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);

        var parts = ((SearchJob)terminal.Emulator.TakeSearchJob()!).Parts;

        Assert.Equal(TextSearch.MostCopied / 900 + 1, parts.Count);
    }

    [Fact]
    public void Without_a_limit_of_time_one_job_finds_it()
    {
        using var terminal = Create();
        terminal.Write($"x\r\n{Lines(500)}");
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);

        Assert.Equal(SearchStatus.Found, terminal.DoJob());
    }

    /// <summary>A job of blank rows only has no text, but the search must go on.</summary>
    [Fact]
    public void Blank_rows_do_not_end_a_search()
    {
        using var terminal = Create();
        terminal.Write("x" + string.Concat(Enumerable.Repeat("\r\n", 50)));
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);

        for (var i = 0; i < 50; i++)
        {
            Assert.Equal(SearchStatus.Searching, Step(terminal));
        }
        Assert.Equal(SearchStatus.Found, Step(terminal));
    }

    /// <summary>The worker stops too, and the next job goes on behind the last part.</summary>
    [Fact]
    public void A_job_ends_between_two_parts_when_its_time_is_over()
    {
        using var terminal = Create();
        terminal.Write($"x\r\n{Lines(20)}");
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);
        var steps = 0;
        for (var status = SearchStatus.Searching; status == SearchStatus.Searching; steps++)
        {
            Assert.InRange(steps, 0, 100);
            var job = terminal.Emulator.TakeSearchJob()!;
            Clock.PerRead = SearchJob.Longest;
            status = Return(terminal, job);
            Clock.PerRead = default;
        }

        Assert.Equal(21, steps);
    }

    /// <summary>Each step gets two new rows, so a search that followed them would never end.</summary>
    [Fact]
    public void Endless_output_does_not_keep_a_search_running()
    {
        using var terminal = Create();
        terminal.Write(Lines(20));
        Start(terminal, "x");

        Find(terminal);
        var status = Step(terminal);
        for (var steps = 0; status == SearchStatus.Searching; steps++)
        {
            Assert.InRange(steps, 0, 100);
            terminal.Write(Lines(2));
            status = Step(terminal);
        }

        Assert.Equal(SearchStatus.NotFound, status);
    }

    [Theory]
    [InlineData(SearchDirection.Next)]
    [InlineData(SearchDirection.Previous)]
    public void Rows_can_leave_the_scrollback_during_a_search(SearchDirection direction)
    {
        using var terminal = Create(scrollback: 10);
        terminal.Write($"x\r\n{Lines(8)}");
        Start(terminal, "x");
        Find(terminal, direction);
        Assert.Equal(SearchStatus.Searching, Step(terminal));

        var job = terminal.Emulator.TakeSearchJob()!;
        terminal.Write(Lines(10));

        var status = Return(terminal, job);
        Assert.Equal(
            SearchStatus.NotFound,
            status == SearchStatus.Searching ? terminal.DoJob() : status
        );
    }

    /// <summary>The job has the text and finds it, and its result is too late.</summary>
    [Theory]
    [InlineData("width")]
    [InlineData("\e[?1049h")]
    [InlineData("\e[?1049h\e[?1049l")]
    [InlineData("reset")]
    public void Text_that_moves_away_ends_a_search(string change)
    {
        using var terminal = Create();
        terminal.Write($"x\r\n{Lines(20)}");
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);
        var job = terminal.Emulator.TakeSearchJob()!;

        switch (change)
        {
            case "width":
                terminal.Emulator.Resize(new TerminalSize(11, 2));
                break;
            case "reset":
                terminal.Emulator.Reset();
                break;
            default:
                terminal.Write(change);
                break;
        }

        Assert.Equal(SearchStatus.Interrupted, Return(terminal, job));
        Assert.Null(terminal.Emulator.TakeSearchJob());
        Assert.Equal(0, terminal.Frame.ScrollOffset);
        Assert.DoesNotContain('X', terminal.Matches());
    }

    [Fact]
    public void A_match_found_in_rows_that_were_cleared_is_dropped()
    {
        using var terminal = Create();
        terminal.Write($"x\r\n{Lines(20)}");
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);
        var job = terminal.Emulator.TakeSearchJob()!;

        terminal.Emulator.ClearScrollback();

        Assert.NotEqual(SearchStatus.Found, Return(terminal, job));
        Assert.Equal(SearchStatus.Searching, terminal.Emulator.Find(SearchDirection.Next));
        Assert.Equal(SearchStatus.NotFound, terminal.Find());
    }

    [Fact]
    public void A_new_height_and_a_cleared_scrollback_do_not_end_a_search()
    {
        using var terminal = Create(rows: 4);
        terminal.Write($"{Lines(20)}x");
        Start(terminal, "x");
        terminal.Emulator.ScrollTo(10);
        Find(terminal);
        Step(terminal);

        terminal.Emulator.Resize(new TerminalSize(10, 2));
        terminal.Emulator.ClearScrollback();

        Assert.Equal(SearchStatus.Found, terminal.DoJob());
        Assert.Equal("..........|X.........", terminal.Matches());
    }

    /// <summary>Rows below the cursor go when the screen gets lower.</summary>
    [Fact]
    public void Rows_can_leave_the_screen_during_a_search()
    {
        using var terminal = Create(rows: 9);
        terminal.Write("x");
        Start(terminal, "x");
        Find(terminal, SearchDirection.Previous);
        Step(terminal);

        terminal.Emulator.Resize(new TerminalSize(10, 2));

        Assert.Equal(SearchStatus.Found, terminal.DoJob());
    }

    [Fact]
    public void A_match_whose_text_changed_meanwhile_is_looked_for_again()
    {
        using var terminal = Create(rows: 3);
        terminal.Write("x\r\nx");
        Start(terminal, "x");
        Find(terminal);
        var job = terminal.Emulator.TakeSearchJob()!;

        terminal.Write("\e[H-");

        Assert.Equal(SearchStatus.Searching, Return(terminal, job));
        Assert.Equal(SearchStatus.Found, terminal.DoJob());
        Assert.Equal("..........|X.........|..........", terminal.Matches());
    }

    /// <summary>A counter beside the match changes while each job runs.</summary>
    [Fact]
    public void A_line_that_changes_all_the_time_does_not_keep_a_search_running()
    {
        using var terminal = Create(rows: 1);
        terminal.Write("x 0");
        Start(terminal, "x");
        Find(terminal);

        SearchStatus status;
        var steps = 0;
        do
        {
            var job = terminal.Emulator.TakeSearchJob()!;
            terminal.Write($"\rx {++steps}");
            status = Return(terminal, job);
        } while (status == SearchStatus.Searching && steps < 100);

        Assert.Equal((SearchStatus.Found, TextSearch.MostAgain + 1), (status, steps));
        Assert.Equal("X.........", terminal.Matches());
    }
}
