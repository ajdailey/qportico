using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>A copy gives the text as it was when it was selected, whatever the program does.</summary>
public sealed class SelectedTextTests
{
    private static TestTerminal Create(int columns = 20, int rows = 5, int scrollback = 100) =>
        new(columns, rows, scrollback);

    private static TestTerminal Selected(string text, SelectionUnit unit = SelectionUnit.Line)
    {
        var terminal = Create().Write(text);
        terminal.Emulator.StartSelection(0, 0, unit);
        return terminal;
    }

    [Theory]
    [InlineData("\e[H\e[Krm -rf ~")]
    [InlineData("\e[H\e[2J")]
    [InlineData("\e[H\e[M")]
    [InlineData("\e[H\e[2L")]
    [InlineData("\e[H\e[3P")]
    [InlineData("\e[H\e[8mls -l")]
    [InlineData("\e#8")]
    [InlineData("\e[?69h\e[1;5s\e[2S")]
    [InlineData("\e[H\u0301\e[Hl\u0301")]
    public void Output_does_not_change_the_copied_text(string output)
    {
        using var terminal = Selected("ls -l\r\nnext");

        terminal.Write(output);

        Assert.Equal("ls -l", terminal.SelectedText());
        Assert.True(terminal.Frame.HasSelection);
    }

    /// <summary>Rows of the scrollback do not change, but the last one can lose its connection.</summary>
    [Fact]
    public void A_wrapped_line_stays_one_line()
    {
        using var terminal = Create(columns: 5, rows: 2).Write("abcdefghijklm");
        terminal.Emulator.ScrollTo(1);
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Line);

        terminal.Write("\e[H\e[2Kx");

        Assert.Equal("abcdefghijklm", terminal.SelectedText());
    }

    /// <summary>Rows that a higher screen takes back can be changed too.</summary>
    [Fact]
    public void Rows_that_come_back_from_the_scrollback_keep_their_text()
    {
        using var terminal = Create(rows: 2).Write("1\r\n2\r\n3\r\n4\r\n5");
        terminal.Emulator.SelectAll();

        terminal.Emulator.Resize(new TerminalSize(20, 4));
        terminal.Write("\e[2J");

        Assert.Equal("1\n2\n3\n4\n5", terminal.SelectedText());
    }

    [Fact]
    public void A_smaller_screen_does_not_shorten_the_copied_text()
    {
        using var terminal = Create(rows: 4).Write("1\r\ntwo\r\n3\r\nfour\e[H");
        terminal.Emulator.SelectAll();

        terminal.Emulator.Resize(new TerminalSize(20, 2));

        Assert.Equal("1\ntwo\n3\nfour", terminal.SelectedText());
        Assert.True(terminal.Frame.SelectionChanged);
    }

    /// <summary>A part of what was selected could be a command of its own.</summary>
    [Theory]
    [InlineData("\e[?1049h")]
    [InlineData("")]
    public void Rows_that_scroll_away_stay_in_the_copied_text(string screen)
    {
        using var terminal = Create(rows: 3, scrollback: 0).Write($"{screen}\e[Hecho \\\r\nrm x");
        terminal.Emulator.SelectAll();

        terminal.Write("\e[S");
        Assert.Equal("echo \\\nrm x", terminal.SelectedText());
        Assert.True(terminal.Frame.SelectionChanged);

        terminal.Write("\e[S");
        Assert.False(terminal.Frame.HasSelection);
        Assert.Equal("", terminal.SelectedText());
    }

    /// <summary>The same for rows that a higher screen took back and output could change.</summary>
    [Fact]
    public void Rows_that_came_back_and_scroll_away_stay_in_the_copied_text()
    {
        using var terminal = Create(rows: 2, scrollback: 3).Write("1\r\n2\r\n3\r\n4\r\n5");
        terminal.Emulator.SelectAll();
        terminal.Write("\a");
        terminal.Emulator.Resize(new TerminalSize(20, 4));

        // The scrollback drops the first two rows; the second one was on the screen.
        terminal.Write("\e[3S\r\n");

        Assert.Equal("2\n3\n4\n5", terminal.SelectedText());
    }

    [Fact]
    public void Keeping_the_text_counts_as_work_once()
    {
        var screen = new TestScreen(20, 5).Write("one\r\ntwo");
        var selection = new SelectionRange(screen.Screen, new WordRules(WordCharacters.Standard));
        selection.All();

        Assert.Equal((40, 0), (selection.BeforeOutput(), selection.BeforeOutput()));
        Assert.DoesNotContain("one", $"{new KeptRow("one", false)}", StringComparison.Ordinal);
    }

    [Fact]
    public void A_new_end_takes_the_text_that_shows_then()
    {
        using var terminal = Selected("one\r\ntwo", SelectionUnit.Character);
        terminal.Emulator.ExtendSelection(2, 0);
        terminal.Write("\e[Hnew");

        // A pointer that stays, or its release, selects nothing new.
        terminal.Emulator.ExtendSelection(2, 0);
        Assert.Equal("one", terminal.SelectedText());

        terminal.Emulator.ExtendSelection(2, 1);
        Assert.Equal("new\ntwo", terminal.SelectedText());
        Assert.False(terminal.Frame.SelectionChanged);
    }

    [Fact]
    public void A_frame_tells_that_the_text_differs()
    {
        using var terminal = Selected("one\r\ntwo");
        Assert.False(terminal.Frame.SelectionChanged);

        terminal.Write("\e[2;1Hmore\r\n\n\n\n");
        Assert.False(terminal.Frame.SelectionChanged);
        terminal.Emulator.StartSelection(0, 0, SelectionUnit.Word);

        terminal.Write("\e[HX");
        Assert.True(terminal.Frame.SelectionChanged);

        terminal.Write("\e[Hm");
        Assert.False(terminal.Frame.SelectionChanged);

        terminal.Write("\e[HX");
        terminal.Emulator.ClearSelection();
        Assert.False(terminal.Frame.SelectionChanged);
    }

    [Theory]
    [InlineData("\e[H\e[31mabc")]
    [InlineData("\e[Habc   ")]
    [InlineData("\e[2;1Hx")]
    [InlineData("\e]4;1;#123456\a")]
    public void Other_changes_do_not_count(string output)
    {
        using var terminal = Selected("abc");

        terminal.Write(output);

        Assert.False(terminal.Frame.SelectionChanged);
    }

    [Fact]
    public void A_rectangle_keeps_its_text()
    {
        using var terminal = Create().Write("abcdef\r\n漢字漢");
        terminal.Emulator.StartSelection(1, 0, SelectionUnit.Rectangle);
        terminal.Emulator.ExtendSelection(3, 1);

        terminal.Write("\e[2Jx");

        Assert.Equal("bcd\n漢字", terminal.SelectedText());
        Assert.True(terminal.Frame.SelectionChanged);
    }

    [Fact]
    public void The_live_text_is_searched_and_shown()
    {
        using var terminal = Selected("old");
        terminal.Write("\e[Hnew");

        terminal.Emulator.StartSearch(new TerminalSearch("new"));

        Assert.StartsWith("new.", terminal.Matches(), StringComparison.Ordinal);
        Assert.StartsWith("new", terminal.Screen(), StringComparison.Ordinal);
    }

    /// <summary>Beyond the limit nothing is copied, because a part could be another command.</summary>
    [Theory]
    [InlineData(5, "hello")]
    [InlineData(4, "")]
    public void The_text_kept_has_a_limit(int most, string copied)
    {
        var screen = new TestScreen().Write("hello");
        var selection = new SelectionRange(
            screen.Screen,
            new WordRules(WordCharacters.Standard),
            most
        );
        selection.Start(new TextPosition(0, 0), SelectionUnit.Word);
        Assert.Equal("hello", selection.Text(CancellationToken.None));

        selection.BeforeOutput();

        Assert.Equal(copied, selection.Text(CancellationToken.None));
        Assert.Equal(copied.Length > 0, selection.Exists);
    }

    /// <summary>Rows that a higher screen brings back count together with those kept before.</summary>
    [Theory]
    [InlineData(5, "1\n2\n3\n4\n5")]
    [InlineData(4, "")]
    public void The_limit_counts_rows_that_come_back(int most, string copied)
    {
        var screen = new TestScreen(20, 2).Write("1\r\n2\r\n3\r\n4\r\n5");
        var selection = new SelectionRange(
            screen.Screen,
            new WordRules(WordCharacters.Standard),
            most
        );
        selection.All();
        selection.BeforeOutput();
        Assert.True(selection.Exists);

        screen.Resize(20, 5);
        selection.Follow();
        selection.BeforeOutput();

        Assert.Equal(copied, selection.Text(CancellationToken.None));
    }

    /// <summary>Only rows that output can change are kept, and only once.</summary>
    [Fact]
    public void Keeping_the_text_of_a_full_scrollback_takes_little_memory()
    {
        using var terminal = Create(columns: 100, rows: 10, scrollback: 20_000);
        terminal.Write(string.Concat(Enumerable.Repeat(new string('x', 98) + "\r\n", 20_000)));
        // The runtime itself can allocate once, while it compiles; the terminal would each round.
        var (first, second) = (long.MaxValue, long.MaxValue);
        for (var round = 0; round < 5; round++)
        {
            terminal.Emulator.SelectAll();
            var before = GC.GetAllocatedBytesForCurrentThread();
            terminal.Emulator.Write("b"u8);
            var between = GC.GetAllocatedBytesForCurrentThread();
            terminal.Emulator.Write("c"u8);
            first = Math.Min(first, between - before);
            second = Math.Min(second, GC.GetAllocatedBytesForCurrentThread() - between);
        }

        Assert.InRange(first, 1, 50_000);
        Assert.Equal(0, second);
    }

    /// <summary>
    /// Each character is looked at once. When the blanks at the end were found one by one in the
    /// copied text, 10,000 rows of them took 55 s.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(1000)]
    public void The_work_of_a_copy_grows_with_its_length(int rows)
    {
        var text = new CopiedText();
        for (var row = 0; row < rows; row++)
        {
            text.Append(new string(' ', 1000));
        }
        text.EndLine(isLast: true);

        Assert.Equal("", text.ToString());
        Assert.Equal(1000 * rows, text.Looked);
        Assert.InRange(text.Capacity, 0, 1000);
    }

    [Theory]
    [InlineData("a b|  ", "a b")]
    [InlineData("a |  b| ", "a   b")]
    [InlineData(" | |a", "  a")]
    [InlineData("a |\n|  |\n|b ", "a\n\nb")]
    [InlineData("a |\n", "a\n")]
    [InlineData("|", "")]
    public void Blanks_at_the_end_of_a_line_go(string parts, string expected)
    {
        var text = new CopiedText();
        foreach (var part in parts.Split('|'))
        {
            if (part == "\n")
            {
                text.EndLine(isLast: false);
            }
            else
            {
                text.Append(part);
            }
        }
        text.EndLine(isLast: true);

        Assert.Equal(expected, text.ToString());
    }

    [Fact]
    public void The_largest_blank_line_is_copied()
    {
        using var terminal = Create(columns: 1000, rows: 50, scrollback: 10_000);
        terminal.Write("x\r\n");
        var blanks = Encoding.ASCII.GetBytes(new string(' ', 1_000_000));
        for (var i = 0; i < 10; i++)
        {
            terminal.Write(blanks);
        }
        terminal.Emulator.StartSelection(0, 20, SelectionUnit.Line);

        Assert.Equal("", terminal.SelectedText());
    }

    [Fact]
    public void A_copy_can_be_canceled()
    {
        using var terminal = Create().Write("text");
        terminal.Emulator.SelectAll();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            terminal.Emulator.SelectedText(cancel.Token)
        );
        Assert.Equal("text", terminal.SelectedText());
    }
}
