using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Lines that are searched in parts.</summary>
public sealed class LinePartsTests
{
    private static TestTerminal Create(int columns, int rows) =>
        new(columns, rows, 1000, partCells: 10);

    private static void Start(TestTerminal terminal, string text, bool isPattern = false) =>
        Assert.Equal(
            SearchStart.Ready,
            terminal.Emulator.StartSearch(new TerminalSearch(text, IsPattern: isPattern))
        );

    /// <summary>Parts of 2 rows, so the text goes over many cuts.</summary>
    [Fact]
    public void Text_is_found_across_the_parts_of_a_long_line()
    {
        using var terminal = Create(columns: 5, rows: 5);
        var text = string.Concat(Enumerable.Range(0, 120).Select(i => $"{i:000}漢"));
        terminal.Write($"start\r\n{text}\r\nend");

        for (var i = 0; i < 118; i++)
        {
            Start(terminal, $"{i:000}漢{i + 1:000}漢{i + 2:000}漢");
            terminal.Emulator.ScrollTo(int.MaxValue);
            Assert.Equal(SearchStatus.Found, terminal.Find());
            Assert.Equal(9, terminal.Matches().Count(char.IsAsciiDigit));
            Assert.Equal(SearchStatus.FoundPastEnd, terminal.Find(SearchDirection.Previous));
        }
    }

    [Fact]
    public void All_matches_of_a_long_line_are_visited_in_both_directions()
    {
        using var terminal = Create(columns: 5, rows: 3);
        terminal.Write(string.Concat(Enumerable.Repeat("abc", 100)));
        var search = new TerminalSearch("bca");
        Start(terminal, search.Text);
        var expected = ReferenceSearch.All(terminal, search);
        Assert.Equal(99, expected.Count);

        Assert.Equal(
            expected.SelectMany(match => match.Cells),
            ReferenceSearch.Marked(terminal, TerminalStyle.Match)
        );
        terminal.Emulator.ScrollTo(int.MaxValue);
        Assert.Equal(expected.Select(match => match.Start), Visit(SearchDirection.Next));
        Assert.Equal(SearchStatus.FoundPastEnd, terminal.Find());
        Assert.Equal(SearchStatus.FoundPastEnd, terminal.Find(SearchDirection.Previous));
        Assert.Equal(
            expected.Select(match => match.Start).Reverse().Skip(1),
            Visit(SearchDirection.Previous).Take(98)
        );

        IEnumerable<int> Visit(SearchDirection direction)
        {
            for (var i = 0; i < 99; i++)
            {
                terminal.Find(direction);
                yield return ReferenceSearch.Marked(terminal, TerminalStyle.CurrentMatch)[0];
            }
        }
    }

    /// <summary>At a cut, <c>^</c> has text before it and a word goes on.</summary>
    [Theory]
    [InlineData("^a", 1)]
    [InlineData("\\ba", 1)]
    [InlineData("a\\b", 1)]
    public void A_cut_is_no_edge_of_a_line_or_word(string pattern, int count)
    {
        using var terminal = Create(columns: 5, rows: 3);
        terminal.Write(new string('a', 200));
        Start(terminal, pattern, isPattern: true);

        Assert.Equal(count, ReferenceSearch.Marked(terminal, TerminalStyle.Match).Count);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 10)]
    [InlineData(5, 11)]
    [InlineData(7, 40)]
    public void The_parts_are_the_same_from_each_of_their_rows(int columns, int cells)
    {
        var terminal = new TestScreen(columns, 3);
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var i = 0; i < 30; i++)
        {
            terminal.Write(new string('a', random.Next(80)) + "\r\n");
        }
        var parts = new LineParts(terminal.Rows, terminal.Screen, cells);

        for (var row = terminal.Rows.First; row < terminal.Rows.End; )
        {
            var part = parts.At(row);
            Assert.Equal(row, part.First);
            Assert.InRange(part.End - part.First, 1, Math.Max(1, 2 * (cells / columns)));
            Assert.Equal(part.IsCut, terminal.Rows.Continues(row - 1));
            for (; row < part.End; row++)
            {
                Assert.Equal(part, parts.At(row));
            }
        }
    }

    [Fact]
    public void A_line_of_one_part_is_not_cut()
    {
        var terminal = new TestScreen(5, 3);
        terminal.Write("1\r\n2\r\n3\r\n" + new string('a', 20));

        var parts = new LineParts(terminal.Rows, terminal.Screen, 20);

        Assert.Equal(new LinePart(3, 7, false), parts.At(5));
    }
}
