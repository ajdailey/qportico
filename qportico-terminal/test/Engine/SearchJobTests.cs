using System.Diagnostics;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The life of a job, its limits, and what the emulator does meanwhile.</summary>
public sealed class SearchJobTests : SearchJobCase
{
    [Fact]
    public void A_search_ends_the_one_before_it()
    {
        using var terminal = Create(rows: 1);
        terminal.Write("a b");
        Start(terminal, "a");
        Find(terminal);
        var first = terminal.Emulator.TakeSearchJob()!;

        Start(terminal, "b");
        Assert.Equal(SearchStatus.None, Return(terminal, first));
        Find(terminal);
        var second = terminal.Emulator.TakeSearchJob()!;
        Find(terminal, SearchDirection.Previous);

        Assert.Equal(SearchStatus.Searching, Return(terminal, second));
        Assert.Equal(SearchStatus.Found, terminal.DoJob());
        Assert.Equal("..B.......", terminal.Matches());
    }

    /// <summary>Quick typing starts a search for each key, and each can leave a slow job behind.</summary>
    [Fact]
    public void Only_two_jobs_are_out_at_a_time()
    {
        using var terminal = Create();
        terminal.Write("abc");
        List<ISearchJob> jobs = [];
        foreach (var text in new[] { "a", "b" })
        {
            Start(terminal, text);
            Find(terminal);
            jobs.Add(terminal.Emulator.TakeSearchJob()!);
            Assert.Null(terminal.Emulator.TakeSearchJob());
        }
        Start(terminal, "c");
        Find(terminal);
        Assert.Null(terminal.Emulator.TakeSearchJob());

        terminal.Emulator.ReturnSearchJob(jobs[0]);
        var current = TakePart(terminal);
        terminal.Emulator.ReturnSearchJob(jobs[1]);
        Assert.Null(terminal.Emulator.TakeSearchJob());

        Assert.Equal(SearchStatus.Found, Return(terminal, current));
        Assert.Equal("..C.......|..........", terminal.Matches());
    }

    [Theory]
    [InlineData("end")]
    [InlineData("dispose")]
    [InlineData("other")]
    public void A_job_that_is_not_wanted_forgets_the_text(string end)
    {
        using var terminal = Create();
        terminal.Write("abc");
        foreach (var isMark in new[] { true, false })
        {
            foreach (var isRun in new[] { true, false })
            {
                Start(terminal, "b");
                if (isMark)
                {
                    _ = terminal.Frame;
                }
                else
                {
                    Find(terminal);
                }
                var job = terminal.Emulator.TakeSearchJob()!;
                if (isRun)
                {
                    job.Run(CancellationToken.None);
                }
                End();
                job.Run(CancellationToken.None);

                Assert.Empty(((SearchJob)job).Parts);
                Assert.Null((job as FindJob)?.Part);
                Assert.Empty((job as MarkJob)?.Marks ?? []);
                Assert.Equal(SearchStatus.None, terminal.Emulator.ReturnSearchJob(job));
            }
        }

        void End()
        {
            switch (end)
            {
                case "end":
                    terminal.Emulator.EndSearch();
                    break;
                case "dispose":
                    terminal.Emulator.Dispose();
                    break;
                default:
                    Start(terminal, "c");
                    break;
            }
        }
    }

    /// <summary>The user ends the search after the job looked at its first line.</summary>
    [Fact]
    public void A_job_that_runs_stops_and_forgets_its_results()
    {
        using var terminal = Create();
        terminal.Write("a\r\nab");
        Start(terminal, "a");
        _ = terminal.Frame;
        var job = (MarkJob)terminal.Emulator.TakeSearchJob()!;
        Assert.Equal(2, job.Parts.Count);
        Clock.OnRead = () =>
        {
            if (job.Done == 1)
            {
                Assert.Single(job.Marks);
                terminal.Emulator.EndSearch();
            }
        };

        job.Run(CancellationToken.None);

        Assert.Equal(1, job.Done);
        Assert.Empty(job.Marks);
    }

    [Fact]
    public void A_job_that_did_not_run_is_done_again()
    {
        using var terminal = Create();
        terminal.Write("x");
        Start(terminal, "x");
        Find(terminal);
        var job = terminal.Emulator.TakeSearchJob()!;
        Assert.Equal(SearchStatus.Searching, terminal.Emulator.ReturnSearchJob(job));

        using var stopped = new CancellationTokenSource();
        stopped.Cancel();
        job = terminal.Emulator.TakeSearchJob()!;
        job.Run(stopped.Token);
        Assert.Equal(SearchStatus.Searching, terminal.Emulator.ReturnSearchJob(job));

        Assert.Equal(SearchStatus.Found, terminal.DoJob());
    }

    [Fact]
    public void A_job_comes_back_once()
    {
        using var terminal = Create();
        using var other = Create();
        terminal.Write("x");
        Start(terminal, "x");
        Find(terminal);
        var job = terminal.Emulator.TakeSearchJob()!;

        Assert.Throws<ArgumentException>(() => other.Emulator.ReturnSearchJob(job));
        Assert.Equal(SearchStatus.Found, Return(terminal, job));
        Assert.Throws<ArgumentException>(() => terminal.Emulator.ReturnSearchJob(job));
    }

    [Fact]
    public void A_job_that_runs_cannot_come_back()
    {
        using var terminal = Create();
        terminal.Write("x");
        Start(terminal, "x");
        Find(terminal);
        var job = terminal.Emulator.TakeSearchJob()!;
        var refused = 0;
        // The job reads the clock while it runs.
        Clock.OnRead = () =>
        {
            Assert.Throws<InvalidOperationException>(() => terminal.Emulator.ReturnSearchJob(job));
            refused++;
        };
        job.Run(CancellationToken.None);
        Clock.OnRead = null;

        Assert.NotEqual(0, refused);
        Assert.Equal(SearchStatus.Found, terminal.Emulator.ReturnSearchJob(job));
    }

    /// <summary>
    /// A worker runs a look that takes until its limit, while this thread writes, captures and starts
    /// another search.
    /// </summary>
    [Fact]
    public async Task The_emulator_goes_on_while_a_job_runs()
    {
        using var terminal = Create(columns: 100, longestLook: SearchQuery.Longest);
        terminal.Write(new string('a', 90));
        Start(terminal, @"(\w+\s?)+:", isPattern: true);
        Find(terminal);
        var job = terminal.Emulator.TakeSearchJob()!;
        var running = new TaskCompletionSource();
        var worker = Task.Run(
            () =>
            {
                running.SetResult();
                job.Run(CancellationToken.None);
            },
            TestContext.Current.CancellationToken
        );
        await running.Task.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);

        terminal.Write("\r\nmore");
        Start(terminal, "more");
        Assert.Equal(SearchStatus.Found, terminal.Find());
        await worker.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);

        Assert.Equal(SearchStatus.Found, terminal.Emulator.ReturnSearchJob(job));
        Assert.Equal(4, terminal.Matches().Count(char.IsUpper));
    }

    /// <summary>
    /// The pattern is harmless on usual lines. The line of the program has thousands of places where it
    /// nearly matches, in ways that double with each word. .NET's time limit is real here.
    /// </summary>
    [Theory]
    [InlineData(SearchDirection.Next)]
    [InlineData(SearchDirection.Previous)]
    public void A_hostile_line_ends_the_search_and_the_engine_goes_on(SearchDirection direction)
    {
        using var terminal = Create(
            columns: 100,
            rows: 100,
            scrollback: 10_000,
            longestLook: SearchQuery.Longest
        );
        var line = string.Concat(Enumerable.Repeat("word words 12 ", 600));
        terminal.Write($"key: 1\r\n{string.Concat(Enumerable.Repeat(line + "\r\n", 20))}key: 2");
        terminal.Emulator.ScrollTo(direction == SearchDirection.Next ? int.MaxValue : 0);
        Start(terminal, @"(\w+\s?)+:", isPattern: true);
        if (direction == SearchDirection.Next)
        {
            Assert.Equal(SearchStatus.Found, terminal.Find(direction));
        }

        // One look of the 20 lines, not one for each.
        Assert.Equal(SearchStatus.TooSlow, Slowest(terminal, direction));
        Assert.Null(terminal.Emulator.TakeSearchJob());

        terminal.Write("\r\nmore");
        terminal.Emulator.ScrollTo(0);
        Assert.Contains("more", TestTerminal.Text(terminal.Frame), StringComparison.Ordinal);
        Start(terminal, "more");
        Assert.Equal(SearchStatus.Found, terminal.Find());
    }

    /// <summary>Goes past the matches that are left, to the hostile line.</summary>
    private static SearchStatus Slowest(TestTerminal terminal, SearchDirection direction)
    {
        var status = terminal.Find(direction);
        for (var i = 0; status == SearchStatus.Found && i < 5; i++)
        {
            status = terminal.Find(direction);
        }
        return status;
    }

    /// <summary>Without the limit this look ends too, after seconds, and finds nothing.</summary>
    [Fact]
    public void One_look_of_a_pattern_has_a_limit()
    {
        SearchQuery.Create(new TerminalSearch(@"(\w+\s?)+:", IsPattern: true), out var query);

        Assert.Throws<TimeoutException>(() => query!.Next(new string('a', 23), 0));
    }

    /// <summary>Text needs no pattern, so it has no limit that can end its search.</summary>
    [Fact]
    public void Text_is_never_too_slow()
    {
        using var terminal = Create(columns: 100, rows: 10, scrollback: 1000);
        terminal.Write(new string('a', 50_000));
        Start(terminal, new string('a', 255) + "b");
        Clock.PerRead = TimeSpan.FromSeconds(1);

        Assert.Equal(SearchStatus.NotFound, terminal.Find());
        Assert.Equal(SearchStatus.NotFound, terminal.Find(SearchDirection.Previous));
    }

    /// <summary>Its looks are short, but there is one for each character.</summary>
    [Fact]
    public void A_part_with_many_looks_has_a_limit_too()
    {
        using var terminal = Create(columns: 100, rows: 1);
        terminal.Write(new string('a', 90));
        Start(terminal, "x*", isPattern: true);
        Find(terminal);
        var job = terminal.Emulator.TakeSearchJob()!;
        Clock.PerRead = SearchQuery.Longest / 50;

        Assert.Equal(SearchStatus.TooSlow, Return(terminal, job));
    }

    /// <summary>
    /// The user's words and the text of the terminal are in the exceptions of .NET. None may reach a
    /// log.
    /// </summary>
    [Fact]
    public void The_words_of_a_search_are_in_no_exception()
    {
        const string Pattern = @"(\w+\s?)+:";
        SearchQuery.Create(new TerminalSearch(Pattern, IsPattern: true), out var query);
        var text = string.Concat(Enumerable.Repeat("mock words ", 800));

        var exception = Assert.Throws<TimeoutException>(() => query!.Next(text, 0));

        Assert.Null(exception.InnerException);
        Assert.DoesNotContain(@"\w+", $"{exception}", StringComparison.Ordinal);
        Assert.DoesNotContain("mock", $"{exception}", StringComparison.Ordinal);
        Assert.Equal(typeof(SearchQuery).FullName, $"{query}");
    }

    /// <summary>
    /// The program fills the scrollback with one line and a mark on each character, against patterns
    /// that need much of the text. No pattern may run in a call of the emulator: those calls here take
    /// a part of the time one look has.
    /// </summary>
    [Theory]
    [InlineData("a.*c|a")]
    [InlineData("(\\w+\\s?)+:")]
    [InlineData("(a?b?){100}c")]
    [InlineData("x*")]
    [InlineData("\\w+$")]
    public void No_pattern_runs_in_a_call_of_the_emulator(string pattern)
    {
        using var terminal = new TestTerminal(
            200,
            50,
            2000,
            clock: TimeProvider.System,
            longestLook: SearchQuery.Longest
        );
        terminal.Write(string.Concat(Enumerable.Repeat("aba\u0301b\u0302", 80_000)));
        Start(terminal, pattern, isPattern: true);
        var calls = new List<TimeSpan>();
        Timed(() => terminal.Emulator.Find(SearchDirection.Previous));
        for (var steps = 0; steps < 10; steps++)
        {
            Timed(terminal.Emulator.Capture);
            if (Timed(terminal.Emulator.TakeSearchJob) is not { } job)
            {
                break;
            }
            job.Run(TestContext.Current.CancellationToken);
            Timed(() => terminal.Emulator.ReturnSearchJob(job));
        }

        // The median, because a busy computer can stop any one of them.
        calls.Sort();
        Assert.InRange(calls[calls.Count / 2], TimeSpan.Zero, SearchQuery.Longest / 5);

        T Timed<T>(Func<T> call)
        {
            var elapsed = Stopwatch.StartNew();
            var result = call();
            calls.Add(elapsed.Elapsed);
            return result;
        }
    }
}
