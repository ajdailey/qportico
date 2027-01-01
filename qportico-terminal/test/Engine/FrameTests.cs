using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Links and wrapped rows of a frame, and the strings of its cells.</summary>
public sealed class FrameTests
{
    private const string End = "\e]8;;\a";

    private static TestTerminal Create(int columns = 20, int rows = 5, int scrollback = 100) =>
        new(columns, rows, scrollback);

    private static string Link(string address, string text, string id = "") =>
        $"\e]8;{(id == "" ? "" : $"id={id}")};{address}\a{text}{End}";

    /// <summary>The number of the link of each cell of a row, from its start to the last link.</summary>
    private static string Links(TerminalFrame frame, int row = 0) =>
        string.Concat(frame.Row(row).ToArray().Select(cell => cell.Link)).TrimEnd('0');

    [Fact]
    public void A_frame_without_links_has_an_empty_list()
    {
        using var terminal = Create();

        var frame = terminal.Write("text").Frame;

        Assert.True(frame.Links.IsEmpty);
        Assert.Null(frame.LinkOf(frame.Row(0)[0]));
    }

    [Fact]
    public void Each_cell_names_its_link()
    {
        using var terminal = Create();

        var frame = terminal
            .Write($"a{Link("x:1", "b漢")}c{Link("x:2", "de")}{Link("x:1", "f")}\r\n")
            .Write($"{Link("x:1", "g", "1")}{Link("x:1", "h", "2")}{Link("x:1", "i", "1")}")
            .Frame;

        Assert.Equal("01110221", Links(frame));
        Assert.Equal("343", Links(frame, 1));
        Assert.Equal(
            [new("x:1", false), new("x:2", false), new("x:1", true), new("x:1", true)],
            frame.Links
        );
        Assert.Equal("x:2", frame.LinkOf(frame.Row(0)[5])!.Address);
    }

    [Fact]
    public void Hidden_text_has_no_link()
    {
        using var terminal = Create();

        var frame = terminal.Write($"\e[8m{Link("x:1", "secret")}\e[ma").Frame;

        Assert.True(frame.Links.IsEmpty);
        Assert.Equal("", Links(frame));
        Assert.Equal("      a", TestTerminal.Text(frame).TrimEnd('|'));
    }

    /// <summary>The colors count as they show: with inverse, dim and the colors of the program.</summary>
    [Theory]
    [InlineData("\e[38;2;16;16;16m", false)]
    [InlineData("\e[31;41m", false)]
    [InlineData("\e[7;48;2;208;208;208m", false)]
    [InlineData("\e[2;38;2;17;17;17m", false)]
    [InlineData("\e]4;1;#101010\a\e[31m", false)]
    [InlineData("\e]11;#d0d0d0\a", false)]
    [InlineData("\e[38;2;17;16;16m", true)]
    [InlineData("\e[7m", true)]
    public void Text_in_the_color_of_its_background_has_no_link(string style, bool hasLink)
    {
        using var terminal = Create().Write($"{style}\e]8;;x:y\aab\e]8;;\a");

        Assert.Equal("a", terminal.Cell(0, 0).Text);
        Assert.Equal(hasLink ? "x:y" : null, terminal.Frame.LinkOf(terminal.Cell(0, 0))?.Address);
        Assert.Equal(hasLink ? 1 : 0, terminal.Frame.Links.Length);
        terminal.Emulator.SelectAll();
        Assert.Equal("ab", terminal.SelectedText());
    }

    /// <summary>A stored row numbers its links itself, from 1 in each row.</summary>
    [Fact]
    public void Links_of_the_scrollback_and_the_screen_do_not_mix()
    {
        using var terminal = Create(rows: 2);
        terminal.Write($"{Link("x:1", "a")}\r\n{Link("x:2", "b")}{Link("x:1", "c")}\r\n");
        terminal.Write($"{Link("x:3", "d")}{Link("x:2", "e")}\r\n{Link("x:4", "f")}");

        terminal.Emulator.ScrollTo(2);
        var frame = terminal.Frame;
        Assert.Equal(["x:1", "x:2"], frame.Links.Select(link => link.Address));
        Assert.Equal(("1", "21"), (Links(frame), Links(frame, 1)));

        terminal.Emulator.ScrollTo(1);
        frame = terminal.Frame;
        Assert.Equal(["x:2", "x:1", "x:3"], frame.Links.Select(link => link.Address));
        Assert.Equal(("12", "31"), (Links(frame), Links(frame, 1)));
    }

    /// <summary>The terminal gives the number of a link that is gone to another one.</summary>
    [Fact]
    public void A_frame_keeps_its_links_when_the_terminal_reuses_their_numbers()
    {
        using var terminal = Create(columns: 100, rows: 2, scrollback: 0);
        var before = terminal.Write(Link("x:old", "a")).Frame;

        for (var i = 0; i <= LinkTable.Capacity; i++)
        {
            terminal.Write($"\r{Link($"x:{i}", "bbbbbbbbbb")}");
        }
        var after = terminal.Frame;

        Assert.Equal("x:old", before.LinkOf(before.Row(0)[0])!.Address);
        Assert.Equal($"x:{LinkTable.Capacity}", after.LinkOf(after.Row(0)[0])!.Address);
        Assert.Equal(1, after.Row(0)[0].Link);
        Assert.Single(after.Links);
    }

    [Fact]
    public void A_frame_has_a_most_number_of_links()
    {
        var links = new FrameLinks();
        links.StartRow(new Numbered(""));

        for (var i = 1u; i <= ushort.MaxValue; i++)
        {
            Assert.Equal(i, links.Number(i));
        }

        Assert.Equal(0, links.Number(ushort.MaxValue + 1));
        Assert.Equal(7, links.Number(7));
        var taken = links.Take();
        Assert.Equal(ushort.MaxValue, taken.Length);
        Assert.Equal("7", taken[6].Address);
        Assert.True(links.Take().IsEmpty);
    }

    [Fact]
    public void The_links_of_a_frame_have_a_most_size()
    {
        var links = new FrameLinks();
        links.StartRow(new Numbered(new string('x', 1000)));

        var last = Enumerable.Range(1, 5000).Select(i => links.Number((uint)i)).ToList();

        Assert.InRange(last.IndexOf(0), LinkTable.MostBytes / 1005, LinkTable.MostBytes / 1000);
    }

    [Fact]
    public void Wrapped_rows_are_marked()
    {
        using var terminal = Create(columns: 4, rows: 3);

        terminal.Write("abcdef\r\nwxyz");
        Assert.Equal([true, false, false], terminal.Frame.Wrapped);

        // The next row is below the view.
        terminal.Write("\r\n1\r\n2");
        terminal.Emulator.ScrollTo(2);
        Assert.Equal([true, false, false], terminal.Frame.Wrapped);
        terminal.Emulator.Resize(new TerminalSize(4, 1));
        terminal.Emulator.ScrollTo(int.MaxValue);
        Assert.Equal("abcd", terminal.Screen());
        Assert.Equal([true], terminal.Frame.Wrapped);
    }

    /// <summary>The fill of a row is not blank after DECALN and has a color after an erase.</summary>
    [Fact]
    public void Cells_that_are_not_stored_are_shown()
    {
        using var terminal = Create(columns: 4, rows: 2);

        terminal.Write("\e#8\e[41m\e[2;3H\e[K");
        var frame = terminal.Frame;

        Assert.Equal("EEEE|EE", TestTerminal.Text(frame));
        Assert.Equal(TestTerminal.Colors.Background, frame.Row(1)[1].Background);
        Assert.Equal(TestTerminal.Colors.Palette[1], frame.Row(1)[2].Background);
        Assert.Equal(TestTerminal.Colors.Palette[1], frame.Row(1)[3].Background);
    }

    [Fact]
    public void Characters_that_stay_are_the_same_strings()
    {
        using var terminal = Create();
        terminal.Write("a漢e\u0301\U0001F600é");

        var (one, two) = (terminal.Frame.Row(0).ToArray(), terminal.Frame.Row(0).ToArray());

        Assert.Equal(
            ["a", "漢", null, "e\u0301", "\U0001F600", null, "é"],
            one[..7].Select(c => c.Text)
        );
        Assert.All(one.Zip(two), pair => Assert.Same(pair.First.Text, pair.Second.Text));
    }

    /// <summary>More characters than places: each string must still be the one asked for.</summary>
    [Fact]
    public void A_place_that_is_taken_is_not_mistaken_for_another_character()
    {
        var (cache, text) = (new TextCache(), new Clusters());
        var source = new ScreenText(text, null);
        for (var round = 0; round < 2; round++)
        {
            for (var scalar = 0xA1; scalar < 0xD800; scalar++)
            {
                var shown = cache.Get((uint)scalar | CellText.NarrowText, source);
                if (shown is not [var only] || only != scalar)
                {
                    Assert.Fail($"{scalar:X}: {shown}");
                }
            }
        }
    }

    /// <summary>Gives each number a link of its own.</summary>
    private sealed class Numbered(string start) : IRowText
    {
        public int Read(uint text, Span<int> scalars) => throw new NotSupportedException();

        public ReadOnlySpan<byte> Link(uint number) =>
            Encoding.ASCII.GetBytes(start + number.ToString(CultureInfo.InvariantCulture));
    }
}
