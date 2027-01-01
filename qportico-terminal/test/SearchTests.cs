using QPortico.Core.Terminal;
using static QPortico.Core.Terminal.SearchDirection;
using static QPortico.Core.Terminal.SearchStatus;

namespace QPortico.Terminal.Tests;

public sealed class SearchTests : ContractTests
{
    private static TestTerminal Search(
        string output,
        TerminalSearch search,
        int columns = 20,
        int rows = 1,
        int scrollback = 100
    )
    {
        var terminal = Create(columns, rows, scrollback);
        terminal.Write(output);
        Assert.Equal(SearchStart.Ready, terminal.Emulator.StartSearch(search));
        return terminal;
    }

    private static TestTerminal Search(
        string output,
        string text,
        int columns = 20,
        int rows = 1,
        int scrollback = 100
    ) => Search(output, new TerminalSearch(text), columns, rows, scrollback);

    [Fact]
    public void All_matches_are_marked_and_the_current_one_apart()
    {
        using var terminal = Search("ab xab ab", "ab", columns: 10);
        Assert.Equal("ab..ab.ab.", terminal.Matches());

        Assert.Equal(Found, terminal.Find());
        Assert.Equal("AB..ab.ab.", terminal.Matches());
        Assert.Equal(Found, terminal.Find());
        Assert.Equal("ab..AB.ab.", terminal.Matches());
        Assert.Equal(Found, terminal.Find(Previous));
        Assert.Equal("AB..ab.ab.", terminal.Matches());

        terminal.Emulator.EndSearch();
        Assert.Equal("..........", terminal.Matches());
        Assert.Equal(None, terminal.Emulator.Find(Next));
    }

    [Fact]
    public void The_search_goes_on_at_the_other_end_and_says_so()
    {
        using var terminal = Search("a1 a2", "a", columns: 5);

        Assert.Equal(
            [Found, Found, FoundPastEnd],
            [terminal.Find(), terminal.Find(), terminal.Find()]
        );
        Assert.Equal("A..a.", terminal.Matches());
        Assert.Equal(FoundPastEnd, terminal.Find(Previous));
        Assert.Equal("a..A.", terminal.Matches());
    }

    [Theory]
    [InlineData(Next)]
    [InlineData(Previous)]
    public void The_only_match_is_found_again(SearchDirection direction)
    {
        using var terminal = Search("x a x", "a", columns: 5);
        Assert.Equal(Found, terminal.Find(direction));

        Assert.Equal(FoundPastEnd, terminal.Find(direction));
        Assert.Equal("..A..", terminal.Matches());
    }

    [Theory]
    [InlineData(Next)]
    [InlineData(Previous)]
    public void Nothing_is_found_without_a_match(SearchDirection direction)
    {
        using var terminal = Search("1\r\n2\r\n3\r\n4", "x", rows: 2);

        Assert.Equal(NotFound, terminal.Find(direction));
        Assert.Null(terminal.Emulator.TakeSearchJob());
        Assert.Equal(0, terminal.Frame.ScrollOffset);
    }

    /// <summary>The rows are x0 to x9; the view shows two of them.</summary>
    [Theory]
    [InlineData(0, Next, "x8", Found)]
    [InlineData(0, Previous, "x9", Found)]
    [InlineData(4, Next, "x4", Found)]
    [InlineData(4, Previous, "x5", Found)]
    [InlineData(8, Previous, "x1", Found)]
    public void The_search_starts_from_the_rows_that_show(
        int offset,
        SearchDirection direction,
        string found,
        SearchStatus status
    )
    {
        using var terminal = Search(Rows(10), "x", columns: 2, rows: 2);
        terminal.Emulator.ScrollTo(offset);

        Assert.Equal(status, terminal.Find(direction));

        Assert.Equal(offset, terminal.Frame.ScrollOffset);
        Assert.Equal(found, CurrentRow(terminal));
    }

    [Fact]
    public void A_current_match_that_does_not_show_is_no_start()
    {
        using var terminal = Search(Rows(10), "x", columns: 2, rows: 2);
        Assert.Equal(Found, terminal.Find());
        terminal.Emulator.ScrollTo(6);

        Assert.Equal(Found, terminal.Find());

        Assert.Equal("x2", CurrentRow(terminal));
    }

    [Fact]
    public void The_view_moves_to_a_match_that_does_not_show()
    {
        using var terminal = Search(Rows(20), "x5", columns: 3, rows: 5);

        Assert.Equal(Found, terminal.Find(Previous));
        Assert.Equal(12, terminal.Frame.ScrollOffset);
        Assert.Equal("x3|x4|x5|x6|x7", terminal.Screen());

        Assert.Equal(SearchStart.Ready, terminal.Emulator.StartSearch(new TerminalSearch("x18")));
        Assert.Equal(Found, terminal.Find());
        Assert.Equal(0, terminal.Frame.ScrollOffset);
    }

    [Theory]
    [InlineData("Text text", "text", false, "Text.text.")]
    [InlineData("Text text", "text", true, ".....text.")]
    [InlineData("ÄÖ äö", "äö", false, "ÄÖ.äö.....")]
    [InlineData("ÄÖ äö", "äö", true, "...äö.....")]
    [InlineData("SS ß", "ß", false, "...ß......")]
    public void Case_counts_only_when_asked(
        string output,
        string text,
        bool matchCase,
        string marks
    )
    {
        using var terminal = Search(output, new TerminalSearch(text, matchCase), columns: 10);

        Assert.Equal(marks, terminal.Matches());
    }

    [Theory]
    [InlineData("etc /etc/ etcs setc", "etc", "etc..etc............")]
    [InlineData("a_b a-b", "a", "....a...............")]
    [InlineData("xa-a-a", "a-a", "...a-a..............")]
    [InlineData("a1 a \u0430a a\u0301 (a)", "a", "...a.......a........")]
    [InlineData("x-foo -foo --foos", "-foo", ".-foo.-foo..........")]
    [InlineData("\U00020000a a\U00020000 a", "a", "........a...........")]
    public void A_whole_word_has_no_letter_beside_it(string output, string text, string marks)
    {
        using var terminal = Search(output, new TerminalSearch(text, WholeWord: true));

        Assert.Equal(marks, terminal.Matches());
    }

    /// <summary>The characters of the user's words are about selecting, not about finding.</summary>
    [Fact]
    public void The_word_characters_of_the_user_do_not_change_whole_words()
    {
        using var terminal = Search("a/b a", new TerminalSearch("a", WholeWord: true), columns: 5);
        Assert.True(WordCharacters.TryCreate("/", out var words));

        terminal.Emulator.SetWordCharacters(words);

        Assert.Equal("a...a", terminal.Matches());
    }

    [Theory]
    [InlineData("a1 b22 c", "[a-z][0-9]+", false, "a1.b22....")]
    [InlineData("a1 b22 c", "^.", false, "a.........")]
    [InlineData("a1 b22 c", "\\w$", false, ".......c..")]
    [InlineData("AB ab", "b", true, "....b.....")]
    [InlineData("AB ab", "b", false, ".B..b.....")]
    [InlineData("abc", "x*", false, "..........")]
    [InlineData("abc", "x*|b", false, "..........")]
    [InlineData("abc", "b|x*", false, ".b........")]
    [InlineData("a-b", ".b", false, ".-b.......")]
    [InlineData("aa b ab", "(.)\\1", false, "aa........")]
    [InlineData("ab cb", "(?<!a)b", false, "....b.....")]
    public void A_pattern_is_found(string output, string pattern, bool matchCase, string marks)
    {
        using var terminal = Search(
            output,
            new TerminalSearch(pattern, matchCase, IsPattern: true),
            columns: 10
        );

        Assert.Equal(marks, terminal.Matches());
    }

    [Fact]
    public void A_whole_word_of_a_pattern_tries_all_its_forms()
    {
        using var terminal = Search(
            "warning warn warns",
            new TerminalSearch("warn|warning", WholeWord: true, IsPattern: true)
        );

        Assert.Equal("warning.warn........", terminal.Matches());
    }

    [Theory]
    [InlineData("a(", SearchStart.Invalid)]
    [InlineData("a)(b", SearchStart.Invalid)]
    [InlineData("[a", SearchStart.Invalid)]
    [InlineData("a\nb", SearchStart.Invalid)]
    [InlineData("(a)\\2", SearchStart.Invalid)]
    [InlineData("((a{100}){100}){100}", SearchStart.TooLarge)]
    [InlineData("a{2147483647}", SearchStart.TooLarge)]
    [InlineData("", SearchStart.Empty)]
    public void A_wrong_pattern_is_a_result(string pattern, SearchStart start)
    {
        using var terminal = Create();
        terminal.Write("a");
        Assert.Equal(SearchStart.Ready, terminal.Emulator.StartSearch(new TerminalSearch("a")));

        foreach (var wholeWord in new[] { false, true })
        {
            var search = new TerminalSearch(pattern, WholeWord: wholeWord, IsPattern: true);
            Assert.Equal(start, terminal.Emulator.StartSearch(search));
        }

        // Not the marks of the search before.
        Assert.Equal('.', terminal.Matches()[0]);
        Assert.Equal(None, terminal.Emulator.Find(Next));
    }

    [Theory]
    [InlineData(256, SearchStart.Ready)]
    [InlineData(257, SearchStart.TooLarge)]
    public void The_length_of_the_text_is_limited(int length, SearchStart start)
    {
        using var terminal = Create(columns: 20, rows: 20);
        var text = new string('a', length);
        terminal.Write(text);

        Assert.Equal(start, terminal.Emulator.StartSearch(new TerminalSearch(text)));
        Assert.Equal(
            start,
            terminal.Emulator.StartSearch(new TerminalSearch(text, IsPattern: true))
        );
        Assert.Equal(start == SearchStart.Ready ? Found : None, terminal.Find());
    }

    [Theory]
    [InlineData("abcdefgh", "defg", 5, "...de|fg...|.....")]
    [InlineData("abcdefghijkl", "defghijk", 5, "...de|fghij|k....")]
    [InlineData("abcd漢字", "d漢", 5, "...d.|漢_...|.....")]
    [InlineData("vwxyz\rabcd漢字", "z", 5, ".....|.....|.....")]
    [InlineData("ab\r\ncd", "bc", 5, ".....|.....|.....")]
    [InlineData("ab   c", "b   c", 5, ".b___|c....|.....")]
    public void A_match_runs_over_the_rows_of_a_wrapped_line(
        string output,
        string text,
        int columns,
        string marks
    )
    {
        using var terminal = Search(output, text, columns, rows: 3);
        Assert.Equal(marks, terminal.Matches());

        if (marks.Any(char.IsLetter))
        {
            Assert.Equal(Found, terminal.Find());
            Assert.Equal(marks.ToUpperInvariant(), terminal.Matches());
        }
    }

    [Fact]
    public void A_match_can_begin_above_the_view()
    {
        using var terminal = Search("abcdefgh\r\nx", "defg", columns: 5, rows: 2);

        Assert.Equal("fg...|.....", terminal.Matches());
        Assert.Equal(Found, terminal.Find(Previous));
        Assert.Equal((1, "...DE|FG..."), (terminal.Frame.ScrollOffset, terminal.Matches()));
    }

    [Theory]
    [InlineData("a漢b漢", "漢", ".漢_.漢_....")]
    [InlineData("a漢b漢", "漢b", ".漢_b......")]
    [InlineData("xe\u0301y e", "e", "....e.....")]
    [InlineData("xe\u0301y e", "e\u0301y", ".e\u0301y.......")]
    [InlineData("a\U0001F600b", "\U0001F600", ".\U0001F600_.......")]
    public void Characters_of_more_than_one_unit_are_marked_whole(
        string output,
        string text,
        string marks
    )
    {
        using var terminal = Search(output, text, columns: 10);

        Assert.Equal(marks, terminal.Matches());
    }

    /// <summary>
    /// One character and a letter with marks find each other. The third column is how many of the
    /// characters in the output are found.
    /// </summary>
    [Theory]
    [InlineData("\u00E9 e\u0301", "\u00E9", 2)]
    [InlineData("\u00E9 e\u0301", "e\u0301", 2)]
    [InlineData("\u00E9 e\u0301", "\u00C9", 2)]
    [InlineData("\u00E9 e\u0301", "E\u0301", 2)]
    [InlineData("\u00E9 e\u0301", "e", 0)]
    [InlineData("\u00E9 e\u0301", "\u0301", 0)]
    [InlineData("e\u0323\u0301 e\u0301\u0323 \u1EB9\u0301 \u00E9\u0323", "e\u0301\u0323", 4)]
    [InlineData("e\u0323\u0301 e\u0301\u0323 \u1EB9\u0301 \u00E9\u0323", "e", 0)]
    [InlineData("\u1ED9 o\u0323\u0302 o\u0302\u0323 \u1ECD\u0302 \u00F4\u0323", "\u1ED9", 5)]
    [InlineData("\uAC01 \u1100\u1161\u11A8 \uAC00\u11A8", "\uAC01", 3)]
    [InlineData("\uAC01 \u1100\u1161\u11A8 \uAC00\u11A8", "\u1100\u1161\u11A8", 3)]
    [InlineData("\uAC01 \u1100\u1161\u11A8 \uAC00\u11A8", "\uAC00", 0)]
    [InlineData("\u0958 \u0915\u093C", "\u0958", 2)]
    [InlineData("\u0958 \u0915\u093C", "\u0915", 0)]
    [InlineData("\u212B \u00C5 A\u030A", "\u212B", 3)]
    [InlineData("\u1E96 h\u0331 H\u0331", "\u1E96", 2)]
    [InlineData("\uFB01 fi", "fi", 2)]
    [InlineData("\uFF21 A", "A", 1)]
    [InlineData("\u0E01\u0E31 \u0E01", "\u0E01", 2)]
    [InlineData("x\u0302 x", "x", 2)]
    [InlineData("x\u0302 x", "\u0302", 1)]
    [InlineData("\u0301e e\u0301", "\u0301", 0)]
    public void Both_forms_of_an_accent_are_equal(string output, string text, int count)
    {
        foreach (var isPattern in new[] { false, true })
        {
            using var terminal = Search(output, new TerminalSearch(text, IsPattern: isPattern));

            var found = terminal.MarkedFrame.Cells.ToArray();
            Assert.Equal(count, found.Count(IsMatch));
        }

        static bool IsMatch(TerminalCell cell) =>
            cell.Width > 0 && cell.Style.HasFlag(TerminalStyle.Match);
    }

    /// <summary>A pattern sees UTF-16 units; one that takes half a character marks it once.</summary>
    [Fact]
    public void A_character_is_never_two_matches()
    {
        using var terminal = Search(
            "\U0001F600e\u0301\u0302a",
            new TerminalSearch(".", IsPattern: true),
            columns: 5
        );

        Assert.Equal(
            [Found, Found, Found, FoundPastEnd],
            Enumerable.Range(0, 4).Select(_ => terminal.Find())
        );
        Assert.Equal("\U0001F600_e\u0301\u0302a.", terminal.Matches());
    }

    [Fact]
    public void Hidden_text_is_not_found()
    {
        using var terminal = Search("a\e[8msecret\e[28mb secret", "secret", columns: 15);

        Assert.Equal(".........secret", terminal.Matches());
        Assert.Equal([Found, FoundPastEnd], [terminal.Find(), terminal.Find()]);
    }

    [Fact]
    public void Blanks_at_the_end_of_a_line_are_not_found()
    {
        using var terminal = Search("a b   ", " ", columns: 8);

        Assert.Equal("._......", terminal.Matches());
    }

    [Fact]
    public void New_output_is_marked_and_changed_text_is_not()
    {
        using var terminal = Search("abc", "abc", columns: 8, rows: 2);
        Assert.Equal(Found, terminal.Find());

        Assert.Equal("ABC.....|.abc....", terminal.Write("\r\nxabc").Matches());
        // The place of the current match stays, but its text is another one.
        Assert.Equal("........|.abc....", terminal.Write("\e[1;2H-").Matches());
        Assert.Equal("ABC.....|.abc....", terminal.Write("\e[1;2Hb").Matches());
    }

    [Fact]
    public void The_current_match_stays_on_its_text_while_output_scrolls()
    {
        using var terminal = Search("1\r\nabc", "abc", columns: 4, rows: 2, scrollback: 2);
        Assert.Equal(Found, terminal.Find());

        terminal.Write("\r\nabc\r\n2");
        Assert.Equal("abc.|....", terminal.Matches());
        terminal.Emulator.ScrollTo(1);
        Assert.Equal("ABC.|abc.", terminal.Matches());

        // It leaves the scrollback, so the search starts from the view.
        terminal.Emulator.ScrollTo(0);
        terminal.Write("\r\n3\r\n4");
        Assert.Equal(FoundPastEnd, terminal.Find());
        Assert.Equal("ABC.|....", terminal.Matches());
    }

    [Fact]
    public void A_new_width_and_the_other_screen_forget_the_current_match()
    {
        using var terminal = Search("ab ab", "ab", columns: 8, rows: 2);
        Assert.Equal(Found, terminal.Find());
        terminal.Emulator.Resize(new TerminalSize(4, 2));
        Assert.Equal("ab.a|b...", terminal.Matches());

        Assert.Equal(Found, terminal.Find());
        Assert.Equal("AB.a|b...", terminal.Matches());
        terminal.Write("\e[?1049h\e[Hab");
        Assert.Equal("ab..|....", terminal.Matches());

        Assert.Equal(Found, terminal.Find());
        terminal.Write("\e[?1049l");
        Assert.Equal("ab.a|b...", terminal.Matches());
    }

    [Fact]
    public void A_new_height_keeps_the_current_match()
    {
        using var terminal = Search("1\r\n2\r\nab", "ab", columns: 4, rows: 3);
        Assert.Equal(Found, terminal.Find());

        terminal.Emulator.Resize(new TerminalSize(4, 2));

        Assert.Equal("....|AB..", terminal.Matches());
    }

    [Fact]
    public void The_text_of_a_search_is_not_in_its_description()
    {
        var search = new TerminalSearch("private", IsPattern: true);

        Assert.DoesNotContain("private", $"{search}", StringComparison.Ordinal);
        Assert.Contains("IsPattern = True", $"{search}", StringComparison.Ordinal);
    }

    private static string Rows(int count) =>
        string.Join("\r\n", Enumerable.Range(0, count).Select(i => $"x{i}"));

    private static string CurrentRow(TestTerminal terminal)
    {
        var row = terminal.Matches().Split('|').ToList().FindIndex(marks => marks.Contains('X'));
        return terminal.Screen().Split('|')[row];
    }
}
