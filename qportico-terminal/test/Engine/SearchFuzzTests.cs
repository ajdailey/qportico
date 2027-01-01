using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Searches between random writes, new sizes and scrolling, also in the middle of a search, and
/// compares marks and matches with <see cref="ReferenceSearch"/>.
/// </summary>
public sealed class SearchFuzzTests
{
    private static readonly string[] _words =
    [
        "a",
        "te",
        "xt",
        "aA",
        "漢",
        "字a",
        " ",
        "e",
        "t a",
        "\u0301",
        "0123",
        "9012",
        "\uD83D",
        "zz",
        "\u00E9",
        "e\u0301",
        "\u1EC7",
        "e\u0302\u0323a",
        "\uAC01",
        "\u1100\u1161\u11A8",
        "\uAC00",
        "e\u200Dx",
        "\u034Ft",
    ];

    private static readonly string[] _patterns =
    [
        "[a-z]+",
        "漢.",
        "\\d{3}",
        "a|text",
        "^.",
        "\\w$",
        "a*",
        "\\s\\S",
        ".*字",
        "[^a]",
        "\u00E9+",
        "[\u00E9\u1EC7]",
        "e\u0301+",
        "e.",
        "\uAC01|\uAC00",
        "x\u200D+",
    ];

    [Fact]
    public void Matches_are_those_of_a_simple_search()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        for (var sent = 0L; sent < TestSettings.FuzzBytes / 8; )
        {
            var (columns, rows) = ScreenFuzzTests.Size(random);
            var clock = new ManualClock();
            using var terminal = new TestTerminal(
                columns,
                rows,
                random.Next(3) * random.Next(20),
                clock: clock
            );
            var history = new StringBuilder($"{columns} by {rows}");
            try
            {
                for (var round = 0; round < 20; round++)
                {
                    sent += Change(terminal, random, history);
                    var search = Any(random);
                    history.Append(CultureInfo.InvariantCulture, $" <{search.Text} {search}>");
                    Assert.Equal(SearchStart.Ready, terminal.Emulator.StartSearch(search));
                    CheckMatches(terminal, search, random);
                    sent += CheckChangesDuringSearch(terminal, clock, search, random, history);
                }
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"Seed {seed}: {history}", exception);
            }
        }
    }

    private static TerminalSearch Any(SeededRandom random)
    {
        var isPattern = random.Next(2) == 0;
        var texts = isPattern ? _patterns : _words;
        return new TerminalSearch(
            texts[random.Next(texts.Length)],
            random.Next(2) == 0,
            random.Next(3) == 0,
            isPattern
        );
    }

    private static int Change(TestTerminal terminal, SeededRandom random, StringBuilder history)
    {
        var output = ScreenFuzzTests.Generate(random);
        history.Append(CultureInfo.InvariantCulture, $" {Convert.ToHexString(output)}");
        terminal.Write(output);
        var emulator = terminal.Emulator;
        switch (random.Next(8))
        {
            case 0:
                var (columns, rows) = ScreenFuzzTests.Size(random);
                history.Append(CultureInfo.InvariantCulture, $" <size {columns} by {rows}>");
                emulator.Resize(new TerminalSize(columns, rows));
                break;
            case 1:
                history.Append(" <clear>");
                emulator.ClearScrollback();
                break;
            case 2:
                history.Append(" <reset>");
                emulator.Reset();
                break;
            case 3 or 4:
                var offset = random.Next(30);
                history.Append(CultureInfo.InvariantCulture, $" <scroll {offset}>");
                emulator.ScrollTo(offset);
                break;
        }
        return output.Length;
    }

    /// <summary>Visits all matches once around, starting from the view.</summary>
    private static void CheckMatches(
        TestTerminal terminal,
        TerminalSearch search,
        SeededRandom random
    )
    {
        var expected = ReferenceSearch.All(terminal, search);
        Assert.Equal(
            expected.SelectMany(match => match.Cells).Order(),
            ReferenceSearch.Marked(terminal, TerminalStyle.Match)
        );
        var isDown = random.Next(2) == 0;
        var direction = isDown ? SearchDirection.Next : SearchDirection.Previous;
        if (expected.Count == 0)
        {
            Assert.Equal(SearchStatus.NotFound, terminal.Find(direction));
            return;
        }
        var frame = terminal.Frame;
        var top = (frame.ScrollbackRows - frame.ScrollOffset) * frame.Size.Columns;
        var bottom = top + frame.Size.Rows * frame.Size.Columns;
        // A match can start above the view and reach into it; then it lies before the view.
        var next = isDown
            ? expected.FindIndex(match => match.Start >= top)
            : expected.FindLastIndex(match => match.Start < bottom);
        var isPastEnd = next < 0;
        if (isPastEnd)
        {
            next = isDown ? 0 : expected.Count - 1;
        }
        for (var visits = Math.Min(expected.Count + 1, 12); visits > 0; visits--)
        {
            Assert.Equal(
                isPastEnd ? SearchStatus.FoundPastEnd : SearchStatus.Found,
                terminal.Find(direction)
            );
            Assert.Contains(terminal.MarkedFrame.Cells.ToArray(), cell =>
                cell.Style.HasFlag(TerminalStyle.CurrentMatch)
            );
            Assert.Equal(
                expected[next].Cells.Order(),
                ReferenceSearch.Marked(terminal, TerminalStyle.CurrentMatch)
            );
            next += isDown ? 1 : -1;
            isPastEnd = next < 0 || next == expected.Count;
            next = (next + expected.Count) % expected.Count;
        }
    }

    private static int CheckChangesDuringSearch(
        TestTerminal terminal,
        ManualClock clock,
        TerminalSearch search,
        SeededRandom random,
        StringBuilder history
    )
    {
        var sent = 0;
        history.Append(" <find>");
        var frame = terminal.Frame;
        // Each row is looked at once at most on each side of the start.
        var most = 2L * (frame.ScrollbackRows + frame.Size.Rows + 1);
        var isChanged = false;
        var status = terminal.Emulator.Find((SearchDirection)random.Next(2));
        for (var steps = 0; status == SearchStatus.Searching; steps++)
        {
            Assert.InRange(steps, 0, most + 1000);
            // The time is over after the first part, so every job has one.
            clock.AfterNextRead = TextSearch.Copying;
            var job = terminal.Emulator.TakeSearchJob()!;
            job.Run(TestContext.Current.CancellationToken);
            // Rarely enough that a search over many parts ends.
            if (random.Next(steps < 20 ? 3 : 300) == 0)
            {
                isChanged = true;
                sent += Change(terminal, random, history);
                most += 2L * terminal.Emulator.Size.Rows;
            }
            status = terminal.Emulator.ReturnSearchJob(job);
        }
        if (status is SearchStatus.Found or SearchStatus.FoundPastEnd)
        {
            var current = ReferenceSearch.Marked(terminal, TerminalStyle.CurrentMatch);
            // Output can change a match before the step that ends the search; it has no mark then.
            Assert.True(isChanged || current.Count > 0);
            Assert.True(
                current.Count == 0
                    || ReferenceSearch
                        .All(terminal, search)
                        .Any(match => match.Cells.Order().SequenceEqual(current))
            );
        }
        else
        {
            Assert.True(
                status == SearchStatus.NotFound || status == SearchStatus.Interrupted,
                $"{status}"
            );
        }
        Assert.Equal(
            ReferenceSearch.All(terminal, search).SelectMany(match => match.Cells).Order(),
            ReferenceSearch.Marked(terminal, TerminalStyle.Match)
        );
        return sent;
    }
}
