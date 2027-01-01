using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class InputTests : ContractTests
{
    private const TerminalModifiers Shift = TerminalModifiers.Shift;
    private const TerminalModifiers Alt = TerminalModifiers.Alt;
    private const TerminalModifiers Control = TerminalModifiers.Control;

    [Theory]
    [InlineData("a", TerminalModifiers.None, "a")]
    [InlineData("é", TerminalModifiers.None, "é")]
    [InlineData("c", Control, "\u0003")]
    [InlineData("C", Control | Shift, "\u0003")]
    [InlineData(" ", Control, "\0")]
    [InlineData("@", Control, "\0")]
    [InlineData("[", Control, "\e")]
    [InlineData("\\", Control, "\u001C")]
    [InlineData("]", Control, "\u001D")]
    [InlineData("^", Control, "\u001E")]
    [InlineData("/", Control, "\u001F")]
    [InlineData("_", Control, "\u001F")]
    [InlineData("?", Control, "\u007F")]
    [InlineData("8", Control, "\u007F")]
    [InlineData("1", Control, "1")]
    [InlineData("b", Alt, "\eb")]
    [InlineData("B", Alt | Shift, "\eB")]
    [InlineData("é", Alt, "\eé")]
    [InlineData("\U0001F600", Alt, "\e\U0001F600")]
    [InlineData("c", Alt | Control, "\e\u0003")]
    [InlineData("", Alt, "")]
    [InlineData(null, TerminalModifiers.None, "")]
    public void Characters_are_sent_as_xterm_does(
        string? character,
        TerminalModifiers modifiers,
        string sent
    )
    {
        using var terminal = Create();

        var key = new TerminalKeyPress(TerminalKey.Character, modifiers, character);

        Assert.Equal(sent.Length > 0, terminal.Emulator.Press(key));
        Assert.Equal(sent, terminal.TakeInput());
    }

    [Theory]
    [InlineData(TerminalKey.Enter, TerminalModifiers.None, "\r")]
    [InlineData(TerminalKey.Enter, Alt, "\e\r")]
    [InlineData(TerminalKey.Tab, TerminalModifiers.None, "\t")]
    [InlineData(TerminalKey.Tab, Shift, "\e[Z")]
    [InlineData(TerminalKey.Backspace, TerminalModifiers.None, "\u007F")]
    [InlineData(TerminalKey.Backspace, Control, "\b")]
    [InlineData(TerminalKey.Backspace, Alt, "\e\u007F")]
    [InlineData(TerminalKey.Escape, TerminalModifiers.None, "\e")]
    [InlineData(TerminalKey.Up, TerminalModifiers.None, "\e[A")]
    [InlineData(TerminalKey.Down, TerminalModifiers.None, "\e[B")]
    [InlineData(TerminalKey.Right, Control, "\e[1;5C")]
    [InlineData(TerminalKey.Left, Alt, "\e[1;3D")]
    [InlineData(TerminalKey.Home, TerminalModifiers.None, "\e[H")]
    [InlineData(TerminalKey.End, Shift, "\e[1;2F")]
    [InlineData(TerminalKey.PageUp, TerminalModifiers.None, "\e[5~")]
    [InlineData(TerminalKey.PageDown, Control, "\e[6;5~")]
    [InlineData(TerminalKey.Insert, TerminalModifiers.None, "\e[2~")]
    [InlineData(TerminalKey.Delete, Control | Shift, "\e[3;6~")]
    [InlineData(TerminalKey.F1, TerminalModifiers.None, "\eOP")]
    [InlineData(TerminalKey.F4, Shift, "\e[1;2S")]
    [InlineData(TerminalKey.F5, TerminalModifiers.None, "\e[15~")]
    [InlineData(TerminalKey.F6, Control, "\e[17;5~")]
    [InlineData(TerminalKey.F10, TerminalModifiers.None, "\e[21~")]
    [InlineData(TerminalKey.F11, TerminalModifiers.None, "\e[23~")]
    [InlineData(TerminalKey.F12, Alt | Control | Shift, "\e[24;8~")]
    public void Keys_are_sent_as_xterm_does(
        TerminalKey key,
        TerminalModifiers modifiers,
        string sent
    )
    {
        using var terminal = Create();

        Assert.True(terminal.Emulator.Press(new TerminalKeyPress(key, modifiers)));
        Assert.Equal(sent, terminal.TakeInput());
        Assert.Equal("", terminal.TakeReplies());
    }

    [Fact]
    public void Every_key_sends_something()
    {
        using var terminal = Create();

        Assert.All(Enum.GetValues<TerminalKey>().Where(key => key != TerminalKey.Character), key =>
            Assert.Equal(
                key
                    is <= TerminalKey.F12
                        or (>= TerminalKey.KeypadEnter and <= TerminalKey.KeypadBegin),
                terminal.Emulator.Press(new TerminalKeyPress(key))
            )
        );
        terminal.Write("\e[=8u");
        Assert.All(Enum.GetValues<TerminalKey>().Where(key => key != TerminalKey.Character), key =>
            Assert.True(terminal.Emulator.Press(new TerminalKeyPress(key)))
        );
    }

    [Theory]
    [InlineData(TerminalKey.Up, TerminalModifiers.None, "\eOA")]
    [InlineData(TerminalKey.Home, TerminalModifiers.None, "\eOH")]
    [InlineData(TerminalKey.Up, Control, "\e[1;5A")]
    [InlineData(TerminalKey.Delete, TerminalModifiers.None, "\e[3~")]
    public void Application_cursor_keys_change_the_keys_without_modifiers(
        TerminalKey key,
        TerminalModifiers modifiers,
        string sent
    )
    {
        using var terminal = Create();
        terminal.Write("\e[?1h");

        terminal.Emulator.Press(new TerminalKeyPress(key, modifiers));

        Assert.Equal(sent, terminal.TakeInput());
    }

    [Theory]
    [InlineData(TerminalKey.Enter, TerminalModifiers.None, "\r\n")]
    [InlineData(TerminalKey.Enter, Alt, "\e\r\n")]
    [InlineData(TerminalKey.KeypadEnter, TerminalModifiers.None, "\r\n")]
    public void Enter_sends_a_line_feed_too_when_the_program_asked(
        TerminalKey key,
        TerminalModifiers modifiers,
        string sent
    )
    {
        using var terminal = Create();
        var press = new TerminalKeyPress(key, modifiers);

        terminal.Write("\e[20h").Emulator.Press(press);
        Assert.Equal(sent, terminal.TakeInput());

        terminal.Write("\e[20l").Emulator.Press(press);
        Assert.Equal(sent[..^1], terminal.TakeInput());
    }

    [Theory]
    [InlineData(TerminalKey.KeypadEnter, "\r", "\eOM")]
    [InlineData(TerminalKey.KeypadAdd, "+", "\eOk")]
    [InlineData(TerminalKey.KeypadSubtract, "-", "\eOm")]
    [InlineData(TerminalKey.KeypadMultiply, "*", "\eOj")]
    [InlineData(TerminalKey.KeypadDivide, "/", "\eOo")]
    [InlineData(TerminalKey.KeypadBegin, "\e[E", "\e[E")]
    public void Keypad_keys_follow_the_keypad_mode(TerminalKey key, string plain, string asked)
    {
        using var terminal = Create();
        var press = new TerminalKeyPress(key);

        terminal.Emulator.Press(press);
        Assert.Equal(plain, terminal.TakeInput());

        terminal.Write("\e=").Emulator.Press(press);
        Assert.Equal(asked, terminal.TakeInput());

        terminal.Write("\e>").Emulator.Press(press);
        Assert.Equal(plain, terminal.TakeInput());
    }

    [Fact]
    public void Application_keypad_keys_have_modifiers()
    {
        using var terminal = Create();

        terminal.Write("\e=").Emulator.Press(new TerminalKeyPress(TerminalKey.KeypadAdd, Alt));

        Assert.Equal("\eO3k", terminal.TakeInput());
    }

    [Fact]
    public void Keypad_5_follows_the_cursor_key_mode()
    {
        using var terminal = Create();

        terminal.Write("\e[?1h").Emulator.Press(new TerminalKeyPress(TerminalKey.KeypadBegin));

        Assert.Equal("\eOE", terminal.TakeInput());
    }

    [Theory]
    [InlineData("\e[?9001h")]
    [InlineData("\e[2h")]
    public void The_program_cannot_change_or_lock_the_other_keys(string output)
    {
        using var terminal = Create();
        terminal.Write(output);

        terminal.Emulator.Press(new TerminalKeyPress(TerminalKey.Character, Control, "c"));

        Assert.Equal("\u0003", terminal.TakeInput());
    }

    [Fact]
    public void Typed_text_is_sent_as_utf8()
    {
        using var terminal = Create();

        terminal.Emulator.Type("漢字 é");
        terminal.Emulator.Type("");

        Assert.Equal("漢字 é", terminal.TakeInput());
    }

    [Fact]
    public void Pasted_line_ends_become_returns_and_controls_are_dropped()
    {
        using var terminal = Create();

        terminal.Emulator.Paste("a\r\nb\nc\rd\te\u0003\u007F\u009B\0f");

        Assert.Equal("a\rb\rc\rd\tef", terminal.TakeInput());
    }

    [Fact]
    public void Pasted_text_is_marked_and_cannot_end_the_mark()
    {
        using var terminal = Create();
        terminal.Write("\e[?2004h");
        Assert.Equal(TerminalModes.BracketedPaste, terminal.Frame.Modes);

        terminal.Emulator.Paste("a\e[201~rm\n\u009B201~");
        Assert.Equal("\e[200~a[201~rm\r201~\e[201~", terminal.TakeInput());

        terminal.Emulator.Paste("\e");
        Assert.Equal("", terminal.TakeInput());
    }

    /// <summary>No text, however its end mark is cut or repeated, gives a second end mark.</summary>
    [Theory]
    [InlineData("\e\e[201~[201~")]
    [InlineData("\u001B\u0001[201~")]
    [InlineData("\u009B201~\u001B[20\u001B[201~1~")]
    [InlineData("\uD83D\e[201~\uDE00")]
    [InlineData("\r\n\e[201~\r\n")]
    public void A_mark_has_one_end(string text)
    {
        using var terminal = Create();
        terminal.Write("\e[?2004h").Emulator.Paste(text);

        var sent = terminal.TakeInput();

        Assert.StartsWith("\e[200~", sent, StringComparison.Ordinal);
        Assert.EndsWith("\e[201~", sent, StringComparison.Ordinal);
        Assert.Equal(2, sent.Count(character => character == '\e'));
        Assert.DoesNotContain(sent[1..^6], c => char.IsControl(c) && c is not '\r');
    }

    [Fact]
    public void Focus_is_sent_when_the_program_asked()
    {
        using var terminal = Create();

        terminal.Emulator.Focus(true);
        Assert.Equal("", terminal.TakeInput());

        terminal.Write("\e[?1004h");
        terminal.Emulator.Focus(true);
        terminal.Emulator.Focus(false);
        Assert.Equal("\e[I\e[O", terminal.TakeInput());
    }
}
