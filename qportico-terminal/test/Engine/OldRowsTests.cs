using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Frames and selections over rows a resize left in their old width, on a screen of 5 columns and 2
/// rows. The rows above it are given as text and width; <c>\</c> marks one that goes on.
/// </summary>
public sealed class OldRowsTests
{
    private readonly OutputInterpreter _output;
    private readonly SelectionRange _selection;
    private readonly TextSearch _search;
    private readonly FrameComposer _frames;

    private readonly Scrollback _scrollback = new(100, new PagePool());

    public OldRowsTests()
    {
        _output = new OutputInterpreter(
            new TerminalSize(5, 2),
            _scrollback,
            TestTerminal.Colors,
            new TestScreen(),
            new WorkBudget()
        );
        _selection = new SelectionRange(_output.Screen, new WordRules(WordCharacters.Standard));
        var screen = _output.Screen;
        var parts = new LineParts(new RowSpace(screen), screen);
        _search = new TextSearch(screen, new Viewport(screen), parts, TimeProvider.System);
        _frames = new FrameComposer(
            screen,
            _output.Modes,
            _output.Palette,
            _selection,
            new SearchMarks(screen, _search, parts, TimeProvider.System)
        );
    }

    private void Keep(string text, int columns)
    {
        var row = new Row(columns);
        var column = 0;
        foreach (var rune in text.TrimEnd('\\').EnumerateRunes())
        {
            var width = WidthTable.Of(rune.Value);
            row.Write(column, rune.Value, width, default);
            column += width;
        }
        row.Wrapped = text.EndsWith('\\');
        _scrollback.Append(row, new RowText());
    }

    private string Select(int row, int column, SelectionUnit unit)
    {
        _selection.Start(new TextPosition(row, column), unit);
        return _selection.Text(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_wider_row_is_cut_at_the_edge_and_joins_nothing()
    {
        Keep("abcdefgh\\", 8);
        Keep("ij", 8);
        _output.Write("x"u8);

        var frame = _frames.Compose(0);

        Assert.Equal("abcde|ij", TestTerminal.Text(frame));
        Assert.Equal([false, false], frame.Wrapped);
        Assert.Equal("abcde", Select(0, 1, SelectionUnit.Word));
        Assert.Equal("abcde", Select(0, 1, SelectionUnit.Line));
        Assert.Equal("ij", Select(1, 0, SelectionUnit.Word));
        _selection.All();
        Assert.Equal("abcde\nij\nx", _selection.Text(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Text_past_the_edge_is_not_selected()
    {
        Keep("      x", 8);

        _selection.All();

        Assert.False(_selection.Exists);
    }

    [Fact]
    public void Half_of_a_wide_character_at_the_edge_is_blank()
    {
        Keep("abcd漢x", 8);
        Keep("", 8);

        var cell = _frames.Compose(0).Row(0)[4];

        Assert.Equal((null, 1), (cell.Text, cell.Width));
        _selection.All();
        Assert.Equal("abcd", _selection.Text(TestContext.Current.CancellationToken));
        Assert.Equal("", Select(0, 4, SelectionUnit.Word));
        _selection.Start(new TextPosition(0, 3), SelectionUnit.Rectangle);
        _selection.Extend(new TextPosition(0, 4));
        Assert.Equal("d", _selection.Text(TestContext.Current.CancellationToken));
        Assert.False(_frames.Compose(0).Row(0)[2].Selected);
    }

    [Fact]
    public void A_narrower_row_goes_on_without_blanks()
    {
        Keep("abc\\", 3);
        Keep("de f", 5);

        var frame = _frames.Compose(0);

        Assert.Equal("abc|de f", TestTerminal.Text(frame));
        Assert.Equal([true, false], frame.Wrapped);
        Assert.Equal("abcde", Select(0, 0, SelectionUnit.Word));
        Assert.Equal("abcde", Select(1, 1, SelectionUnit.Word));
        Assert.Equal("abcde", Select(0, 4, SelectionUnit.Word));
        Assert.Equal("abcde f", Select(1, 0, SelectionUnit.Line));
    }

    /// <summary>The cells past the end of the old row must be blank, not those of a row before.</summary>
    [Fact]
    public void Cells_a_narrower_row_does_not_have_are_blank()
    {
        Keep("abcde", 5);
        Keep("xyz", 3);

        var row = _frames.Compose(0).Row(1).ToArray();

        Assert.Equal(["x", "y", "z", null, null], row.Select(cell => cell.Text));
        Assert.All(row, cell => Assert.Equal(1, cell.Width));
        Assert.All(row, cell => Assert.Equal(TestTerminal.Colors.Background, cell.Background));
        Assert.Equal("", Select(1, 4, SelectionUnit.Word));
        Assert.Equal("xyz", Select(1, 2, SelectionUnit.Word));
    }

    [Theory]
    [InlineData("e", 1)]
    [InlineData("f", 0)]
    [InlineData("ei", 0)]
    [InlineData("i", 1)]
    [InlineData("kl漢m", 1)]
    [InlineData("n", 0)]
    public void Only_text_that_shows_is_found(string text, int count)
    {
        Keep("abcdefgh\\", 8);
        Keep("ij\\", 3);
        Keep("kl\\", 2);
        Keep("漢m", 5);
        Keep("abcd漢n", 8);
        Assert.Equal(
            SearchStart.Ready,
            SearchQuery.Create(new TerminalSearch(text), out var query)
        );
        _search.Start(query);

        Assert.Equal(
            count == 0 ? SearchStatus.NotFound : SearchStatus.Found,
            Find(SearchDirection.Previous)
        );
        Assert.Equal(
            count == 0 ? SearchStatus.NotFound : SearchStatus.FoundPastEnd,
            Find(SearchDirection.Next)
        );
    }

    private SearchStatus Find(SearchDirection direction)
    {
        _search.Find(direction);
        while (_search.Take() is { } job)
        {
            job.Run(CancellationToken.None);
            job.Finish();
            _search.Return(job);
        }
        return _search.Status;
    }
}
