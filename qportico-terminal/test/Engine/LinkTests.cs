using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>OSC 8: which address, or none, each cell gets.</summary>
public sealed class LinkTests
{
    private const string Http = "http://a/";
    private const string Start = $"\e]8;;{Http}\e\\";
    private const string End = "\e]8;;\e\\";

    [Theory]
    [InlineData($"a{Start}b{End}c", $"-|{Http}|-")]
    [InlineData($"\e]8;;{Http}\ab\e]8;;\ac", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;;x:y\e\\b", $"{Http}|x:y")]
    // Only an address of printable ASCII without blanks counts, and any refused one ends the last.
    [InlineData($"{Start}a\e]8;;http://b/ c\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;;http://b/é\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;;http://b/\u202E\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;;http://b/\u009C\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;;http://b/\r\n\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;;http://b/\u007F\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;http://b/\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8\e\\b", $"{Http}|-")]
    [InlineData($"{Start}a\e]8;id=x;\e\\b", $"{Http}|-")]
    [InlineData("\e]8;;!~;;:\e\\a", "!~;;:")]
    // The first id counts; an empty one is none.
    [InlineData($"\e]8;id=x;{Http}\e\\a", $"{Http}#x")]
    [InlineData($"\e]8;k=v:id=x:id=y;{Http}\e\\a", $"{Http}#x")]
    [InlineData($"\e]8;id=;{Http}\e\\a", Http)]
    [InlineData($"\e]8;xid=y;{Http}\e\\a", Http)]
    // What keeps the current link and what ends it.
    [InlineData($"{Start}\e[1;31ma\e[mb", $"{Http}|{Http}")]
    [InlineData($"\e7{Start}\e8ab", $"{Http}|{Http}")]
    [InlineData($"{Start}\e7{End}\e8a", "-")]
    [InlineData($"{Start}a\e[!pb", $"{Http}|-")]
    [InlineData($"{Start}\eca", "-")]
    [InlineData($"{Start}\e[?1049h\e[?1049la", "-")]
    [InlineData($"\e[?47h{Start}\e[?47la", "-")]
    [InlineData($"{Start}\e[?47lab", $"{Http}|{Http}")]
    [InlineData($"{Start}a\e]8;;http://b/\u0018b", $"{Http}|{Http}")]
    [InlineData($"{Start}a\e]2;8;;\e\\b", $"{Http}|{Http}")]
    // Cells that no text was written to have none.
    [InlineData($"{Start}a\e[C\eb", $"{Http}|-")]
    [InlineData($"{Start}abc\r\e[X", $"-|{Http}|{Http}")]
    [InlineData($"{Start}ab\r\e[@", $"-|{Http}|{Http}")]
    [InlineData($"{Start}\e[2Ka", $"{Http}|-")]
    [InlineData($"{Start}ab{End}\rx", $"-|{Http}")]
    [InlineData($"{Start}\e#8", "-")]
    [InlineData($"{Start}a{End}\u0301b", $"{Http}|-")]
    [InlineData($"{Start}a\e[2b{End}", $"{Http}|{Http}|{Http}")]
    [InlineData($"{Start}漢", $"{Http}|{Http}")]
    public void Each_cell_gets_its_link(string output, string links)
    {
        var screen = new TestScreen().Write(output);

        var count = links.Split('|').Length;
        var row = screen.Screen.Rows[0];
        Assert.Equal(
            links,
            string.Join('|', Enumerable.Range(0, count).Select(column => Link(screen, row, column)))
        );
        Assert.Equal("-", Link(screen, row, 19));
    }

    [Theory]
    [InlineData(LinkCommand.LongestAddress, true)]
    [InlineData(LinkCommand.LongestAddress + 1, false)]
    [InlineData(9000, false)]
    public void An_address_has_a_longest_length(int length, bool stored)
    {
        var address = new string('x', length);

        var screen = new TestScreen().Write($"{Start}a\e]8;;{address}\e\\b");

        Assert.Equal(stored ? address : "-", Link(screen, screen.Screen.Rows[0], 1));
        Assert.Equal((2083, 250), (LinkCommand.LongestAddress, LinkCommand.LongestId));
    }

    [Theory]
    [InlineData(LinkCommand.LongestId, true)]
    [InlineData(LinkCommand.LongestId + 1, false)]
    [InlineData(9000, null)]
    public void A_link_with_a_long_id_has_none(int length, bool? stored)
    {
        var id = new string('x', length);

        var screen = new TestScreen().Write($"{Start}a\e]8;id={id};x:y\e\\b");

        // A string over the parser's limit loses its address too.
        var link =
            stored == null ? "-"
            : stored.Value ? $"x:y#{id}"
            : "x:y";
        Assert.Equal(link, Link(screen, screen.Screen.Rows[0], 1));
    }

    /// <summary>The number of a string cut inside its number is not known, so it can be a link.</summary>
    [Theory]
    [InlineData("8", "-")]
    [InlineData("8;", "-")]
    [InlineData("2;", Http)]
    public void A_string_without_its_end_can_end_the_link(string start, string link)
    {
        var fill = start.EndsWith(';') ? 'x' : '0';
        var screen = new TestScreen().Write($"{Start}a\e]{start}{new string(fill, 9000)}\e\\b");

        Assert.Equal(link, Link(screen, screen.Screen.Rows[0], 1));
    }

    [Fact]
    public void A_link_stays_with_its_text()
    {
        var screen = new TestScreen(4, 2).Write($"{Start}abcdef{End}\r\n\e]8;id=2;x:y\e\\ghi{End}");
        Assert.Equal(1, screen.Links.Count - 1);

        screen.Write("\r\n\r\n");
        Assert.Equal(["abcd\\", "ef", "ghi"], screen.Kept);
        Assert.Equal(["http://a/", "http://a/", "x:y#2"], Stored(screen));

        // Back on the screen, wrapped again and then cut.
        screen.Resize(3, 8);
        Assert.Equal(Http, Link(screen, screen.Screen.Rows[1], 2));
        Assert.Equal("x:y#2", Link(screen, screen.Screen.Rows[2], 0));
        Assert.Equal("-", Link(screen, screen.Screen.Rows[3], 0));
    }

    /// <summary>
    /// bash, zsh and fish turn bracketed paste on when they show a prompt. A link that a program left
    /// open would take the prompt and the user's input.
    /// </summary>
    [Theory]
    [InlineData("\e[?2004h", "-")]
    [InlineData("\e[?25;2004h", "-")]
    [InlineData("\e[?2004l", Http)]
    [InlineData("\e[?25h", Http)]
    [InlineData("", Http)]
    public void A_prompt_ends_the_link(string output, string link)
    {
        var screen = new TestScreen().Write($"{Start}a{output}b");

        Assert.Equal(Http, Link(screen, screen.Screen.Rows[0], 0));
        Assert.Equal(link, Link(screen, screen.Screen.Rows[0], 1));
    }

    /// <summary>
    /// A link left open would take the output of later commands. A program on the other screen owns
    /// all of it and can write one link over several rows.
    /// </summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\v")]
    [InlineData("\f")]
    [InlineData("\eD")]
    [InlineData("\eE")]
    public void A_line_feed_on_the_main_screen_ends_the_link(string feed)
    {
        var main = new TestScreen().Write($"{Start}a{feed}\rb");
        var other = new TestScreen().Write($"\e[?1049h\e[H{Start}a{feed}\rb");

        Assert.Equal(Http, Link(main, main.Screen.Rows[0], 0));
        Assert.Equal("-", Link(main, main.Screen.Rows[1], 0));
        Assert.Equal(Http, Link(other, other.Screen.Rows[1], 0));
    }

    [Theory]
    [InlineData("abcdef")]
    [InlineData("a\r\e[Bbbbbbb")]
    public void A_line_that_wraps_keeps_its_link(string text)
    {
        var screen = new TestScreen(4, 4).Write($"{Start}{text}");

        var last = screen.Screen.Rows[screen.Screen.Line];
        Assert.Equal(Http, Link(screen, last, 0));
    }

    [Fact]
    public void The_other_screen_keeps_its_links()
    {
        var screen = new TestScreen().Write($"{Start}a\e[?47h\e[H\e]8;;x:y\e\\b\e[?47l");

        screen.Links.Sweep(screen.Screen);

        Assert.Equal(2, screen.Links.Count);
        Assert.Equal(Http, Link(screen, screen.Screen.Rows[0], 0));
        screen.Write("\e[?47h");
        Assert.Equal("x:y", Link(screen, screen.Screen.Rows[0], 0));
    }

    /// <summary>Gives the link of a cell as address, <c>#</c> and id.</summary>
    internal static string Link(TestScreen screen, Row row, int column, IRowText? text = null)
    {
        var number = row.StyleAt(column).Link;
        return number == 0
            ? "-"
            : Encoding
                .ASCII.GetString((text ?? screen.Screen.Text).Link(number))
                .Replace((char)LinkCommand.Separator, '#');
    }

    private static List<string> Stored(TestScreen screen)
    {
        var (view, scrollback) = (new RowView(), screen.Screen.Scrollback);
        var links = new List<string>();
        for (var number = scrollback.First; number < scrollback.End; number++)
        {
            view.Show(scrollback.PageOf(number), number);
            links.Add(Link(screen, view.Cells, 0, view.Text));
        }
        return links;
    }
}
