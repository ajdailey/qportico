using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What the owner of the engine learns and controls: reports, updates, hidden output.</summary>
public sealed class InterpreterTests
{
    private static string Base64(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Title_bell_and_copied_text_are_reported_once_per_write()
    {
        var output = string.Concat(
            Enumerable.Range(0, 100).Select(i => $"\a\e]2;{i}\a\e]52;c;{Base64($"{i}")}\a")
        );

        var screen = new TestScreen().Write(output);

        Assert.Equal(["title 99", "bell", "copy 99"], screen.Events);
        Assert.Equal(3, screen.Write("\e]2;99\ax").Events.Count);
        Assert.Equal("bell", screen.Write("\a").Events[^1]);
    }

    [Theory]
    [InlineData("\e]2;a\u202Eb\u0085c\a", "title abc")]
    [InlineData("\e]0;é;b\e\\", "title é;b")]
    [InlineData("\e]2;a\a\e[22t\e]2;b\a\e[23t", "title a")]
    [InlineData("\e]2;a\a\e[22;1t\e]2;b\a\e[23;1t", "title b")]
    [InlineData("\e]2;a\a\ec", "title a")]
    [InlineData("\e]1;a\a", null)]
    [InlineData("\e]2;a\a\e]2\a", null)]
    public void The_title_comes_from_these_strings(string output, string? title) =>
        Assert.Equal(title == null ? [] : [title], new TestScreen().Write(output).Events);

    [Theory]
    [InlineData("c;dGV4dA==", "text")]
    [InlineData(";dGV4dA==", "text")]
    [InlineData("p;dGV4dA==", "text")]
    [InlineData("c;w6k=", "é")]
    [InlineData("c;YQkKDWI=", "a\t\n\rb")]
    // ESC [ 2 0 1 ~ ends a marked paste, NUL, DEL and U+009B are controls too.
    [InlineData("c;YRtbMjAxfgB/wptiPg==", "a[201~b>")]
    [InlineData("c;?", null)]
    [InlineData("c;", null)]
    [InlineData("dGV4dA==", null)]
    [InlineData("", null)]
    [InlineData("c;dGV4dA", null)]
    [InlineData("c;dGV4dA==;x", null)]
    [InlineData("c;!!!!", null)]
    [InlineData("c;/////w==", null)]
    [InlineData("c;Gw==", null)]
    public void A_request_to_copy_holds_text(string request, string? text)
    {
        var screen = new TestScreen().Write($"\e]52;{request}\a");

        Assert.Equal(text == null ? [] : [$"copy {text}"], screen.Events);
        Assert.Equal("", screen.TakeReplies());
    }

    [Theory]
    [InlineData(6141, true)]
    [InlineData(6142, false)]
    public void Text_to_copy_has_a_longest_length(int length, bool copied)
    {
        var screen = new TestScreen().Write($"\e]52;;{Base64(new string('x', length))}\a");

        Assert.Equal(copied ? [length + "copy ".Length] : [], screen.Events.Select(e => e.Length));
    }

    [Fact]
    public void An_open_string_hides_output_until_the_owner_ends_it()
    {
        var screen = new TestScreen().Write("a\e]2;b");
        Assert.Equal(3, screen.Interpreter.HiddenBytes);
        screen.Write(new string('x', 100_000));
        Assert.Equal(100_003, screen.Interpreter.HiddenBytes);
        Assert.Equal("a||||", screen.Text);

        screen.Interpreter.ShowOutput();

        Assert.Equal(0, screen.Interpreter.HiddenBytes);
        Assert.Equal("acd||||", screen.Write("cd\a").Text);
        Assert.Equal(["bell"], screen.Events);
    }

    [Theory]
    [InlineData("\e]2;b\e", "\\")]
    [InlineData("\eP$qm", "\\")]
    [InlineData("\e_x", "")]
    public void The_end_of_a_string_after_it_was_ended_is_text(string open, string text)
    {
        var screen = new TestScreen().Write(open);

        screen.Interpreter.ShowOutput();

        Assert.Equal($"{text}x||||", screen.Write($"{text}x").Text);
        Assert.Equal("", screen.TakeReplies());
        Assert.Empty(screen.Events);
    }

    /// <summary>The last byte is left out, so that each output ends inside something.</summary>
    [Theory]
    [InlineData("a\e[33")]
    [InlineData("\e[")]
    [InlineData("é")]
    [InlineData("a")]
    public void Without_an_open_string_nothing_is_ended(string output)
    {
        var bytes = Encoding.UTF8.GetBytes(output);
        var (one, two) = (new TestScreen(), new TestScreen());
        one.Write(bytes.AsSpan(0, bytes.Length - 1));
        two.Write(bytes.AsSpan(0, bytes.Length - 1));

        one.Interpreter.ShowOutput();

        Assert.True(one.Write("1mx").Shows(two.Write("1mx")));
    }

    [Theory]
    [InlineData("\e[?2026h", true)]
    [InlineData("\e[?2026h\e[?2026l", false)]
    [InlineData("\e[?2026h\e[!p", false)]
    [InlineData("\e[?2026h\ec", false)]
    public void A_marked_update_lasts_until_its_end(string output, bool updating)
    {
        var screen = new TestScreen().Write(output);
        Assert.Equal(updating, screen.Modes[Mode.Updating]);

        screen.Interpreter.EndUpdate();
        Assert.False(screen.Modes[Mode.Updating]);
    }

    /// <summary>After an erase, a row stores no cells. Scrolling its last two stores all before them.</summary>
    [Fact]
    public void Scrolling_next_to_a_wide_margin_counts_the_cells_it_stores()
    {
        var screen = new TestScreen(1000, 100, scrollback: 0).Write("\e[?69h\e[999;1000s");

        screen.WriteOnce("\e[2J\e[S"u8);

        Assert.InRange(screen.Budget.Done, 100 * 1000, 120 * 1000);
    }

    [Fact]
    public void A_new_size_keeps_a_sequence_that_has_begun()
    {
        var screen = new TestScreen(5, 2).Write("a\e[");
        screen.Interpreter.Resize(new TerminalSize(4, 3));

        Assert.Equal("\e[8;3;4t", screen.Write("18t").TakeReplies());
    }
}
