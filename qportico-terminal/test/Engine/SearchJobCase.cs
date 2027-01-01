using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What the tests of the jobs of a search share. The jobs run on the test's thread.</summary>
public abstract class SearchJobCase
{
    private protected ManualClock Clock { get; } = new();

    private protected TestTerminal Create(
        int columns = 10,
        int rows = 2,
        int scrollback = 1000,
        TimeSpan? longestLook = null
    ) => new(columns, rows, scrollback, clock: Clock, longestLook: longestLook);

    private protected static void Start(
        TestTerminal terminal,
        string text,
        bool isPattern = false
    ) =>
        Assert.Equal(
            SearchStart.Ready,
            terminal.Emulator.StartSearch(new TerminalSearch(text, IsPattern: isPattern))
        );

    private protected static string Lines(int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"{i}\r\n"));

    /// <summary>Takes a job with one part, because the time to copy is over after it.</summary>
    private protected ISearchJob TakePart(TestTerminal terminal)
    {
        Clock.AfterNextRead = TextSearch.Copying;
        var job = terminal.Emulator.TakeSearchJob();
        Assert.NotNull(job);
        return job;
    }

    /// <summary>Looks at one part.</summary>
    private protected SearchStatus Step(TestTerminal terminal) =>
        Return(terminal, TakePart(terminal));

    private protected static SearchStatus Return(TestTerminal terminal, ISearchJob job)
    {
        job.Run(CancellationToken.None);
        return terminal.Emulator.ReturnSearchJob(job);
    }

    private protected static void Find(
        TestTerminal terminal,
        SearchDirection direction = SearchDirection.Next
    ) => Assert.Equal(SearchStatus.Searching, terminal.Emulator.Find(direction));
}
