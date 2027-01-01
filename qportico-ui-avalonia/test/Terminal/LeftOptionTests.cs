using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Terminal.Engine;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>
/// The left Option key as Alt, up to what the program gets. The events have the values that the toolkit documents
/// for macOS, so the test runs on every system.
/// </summary>
public sealed class LeftOptionTests : ITerminalEmulatorEvents, IDisposable
{
    private const ulong _left = 0x80020;
    private const ulong _right = 0x80040;
    private const ulong _both = _left | _right;

    private readonly TerminalFixture _fixture = new(new MacTraits());
    private readonly StringBuilder _sent = new();
    private readonly ITerminalEmulator _emulator;

    public LeftOptionTests()
    {
        _emulator = new EngineEmulatorFactory(new PictureBudget()).Create(
            new TerminalSize(20, 5),
            0,
            new TerminalColors(Frames.Text, Frames.Paper, Frames.Red, new Rgb[16]),
            this
        );
        _fixture.Input.Emulator = _emulator;
        _fixture.Terminal.LeftOptionAsAlt = true;
    }

    public void Dispose()
    {
        _emulator.Dispose();
        _fixture.Dispose();
    }

    /// <summary>What a program asked for, and what Option+E, a dead key, sends then: the codes of Alt+E.</summary>
    [AvaloniaTheory]
    [InlineData("", "\ee")]
    [InlineData("\e[>4;1m", "\ee")]
    [InlineData("\e[>4;2m", "\e[27;3;101~")]
    [InlineData("\e[=1u", "\e[101;3u")]
    [InlineData("\e[=3u", "\e[101;3u\e[101;3:3u")]
    [InlineData("\e[=8u", "\e[57443;3u\e[101;3u")]
    [InlineData("\e[=31u", "\e[57443;3u\e[101;3u\e[101;3:3u\e[57443;1:3u")]
    public void A_dead_key_is_Alt_in_every_form_of_the_keys(string asked, string sent)
    {
        Ask(asked);

        Assert.True(Press(_left, "", "\u00b4", "e"));

        Assert.Equal(sent, Taken());
    }

    /// <summary>
    /// Sides, the character with and without Option, Shift, Ctrl, and what is sent. The name of the key follows the
    /// character with Option, so it does not count.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(_left, "\u0192", "f", KeyModifiers.None, "\ef")]
    [InlineData(_left, "\u00cf", "F", KeyModifiers.Shift, "\eF")]
    [InlineData(_both, "\u0192", "f", KeyModifiers.None, "\ef")]
    // Without a side, as from a program that makes keys.
    [InlineData(0x80000ul, "\u0192", "f", KeyModifiers.None, "\ef")]
    [InlineData(_left, "\u0192", "f", KeyModifiers.Control, "\e\u0006")]
    // A Russian layout: Alt keeps its character, Ctrl takes that of the place.
    [InlineData(_left, "\u0192", "\u0430", KeyModifiers.None, "\e\u0430")]
    [InlineData(_left, "\u0192", "\u0430", KeyModifiers.Control, "\e\u0005")]
    [InlineData(_left, "\u0192", null, KeyModifiers.None, "\ee")]
    public void The_character_is_that_without_Option(
        ulong sides,
        string with,
        string? without,
        KeyModifiers held,
        string sent
    )
    {
        Assert.True(Press(sides, with, with, without, held));

        Assert.Equal(sent, Taken());
    }

    [AvaloniaFact]
    public void The_right_key_types_characters()
    {
        Assert.False(Press(_right, "\u20ac", "\u20ac", "e"));
        Type("\u20ac");

        Assert.Equal("\u20ac", Taken());
    }

    [AvaloniaFact]
    public void Without_the_setting_the_left_key_types_too()
    {
        _fixture.Terminal.LeftOptionAsAlt = false;

        Assert.False(Press(_left, "\u20ac", "\u20ac", "e"));
        Type("\u20ac");

        Assert.Equal("\u20ac", Taken());
    }

    [AvaloniaFact]
    public void Other_systems_do_not_look_at_the_setting()
    {
        using var linux = new TerminalFixture();
        linux.Terminal.LeftOptionAsAlt = true;
        var e = Event(_left, "m", "m", null);

        linux.Terminal.RaiseEvent(e);

        Assert.Equal("m", linux.Input.Presses[^1].Character);
    }

    /// <summary>The right key started an accent, so the system needs the next key.</summary>
    [AvaloniaFact]
    public void An_accent_that_waits_gets_the_next_key()
    {
        _fixture.Terminal.ShowPreedit("\u00b4");
        Assert.False(Press(_left, "\u0192", "\u0192", "f"));

        _fixture.Terminal.ShowPreedit("");
        Assert.True(Press(_left, "\u0192", "\u0192", "f"));

        Assert.Equal("\ef", Taken());
    }

    /// <summary>An input method that is selected but composes nothing hides the name of each key.</summary>
    [AvaloniaFact]
    public void A_key_that_an_input_method_could_take_is_Alt_too()
    {
        Assert.True(Press(_left, "\u0192", "\u0192", "f", key: Key.ImeProcessed));

        Assert.Equal("\ef", Taken());
    }

    [AvaloniaFact]
    public void Cmd_stays_with_the_system()
    {
        Assert.False(Press(_left, "\u0192", "\u0192", "f", KeyModifiers.Meta));

        Assert.Equal("", Taken());
    }

    public void Input(ReadOnlyMemory<byte> input) =>
        _sent.Append(Encoding.UTF8.GetString(input.Span));

    public void Reply(ReadOnlyMemory<byte> reply) { }

    public void Title(string title) { }

    public void Bell() { }

    public void CopyRequested(TerminalCopyRequest request) { }

    public void TransferOffered(TransferDirection direction) { }

    private void Ask(string sequence) => _emulator.Write(Encoding.ASCII.GetBytes(sequence));

    private string Taken()
    {
        var sent = _sent.ToString();
        _sent.Clear();
        return sent;
    }

    private void Type(string text) =>
        _fixture.Terminal.RaiseEvent(
            new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text }
        );

    /// <summary>Presses and releases Option and the key in the place of E.</summary>
    /// <returns>True when the press was handled: the toolkit then asks for no text and starts no accent.</returns>
    private bool Press(
        ulong sides,
        string? text,
        string? symbol,
        string? without,
        KeyModifiers held = KeyModifiers.None,
        Key key = Key.None
    )
    {
        Raise(Option(down: true));
        var press = Event(sides, text, symbol, without, held, key);
        Raise(press);
        Raise(Event(sides, null, symbol, null, held, key, down: false));
        Raise(Option(down: false));
        return press.Handled;
    }

    private void Raise(KeyEventArgs e) => _fixture.Terminal.RaiseEvent(e);

    private static KeyEventArgs Option(bool down) =>
        new()
        {
            RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent,
            Key = Key.LeftAlt,
            PhysicalKey = PhysicalKey.AltLeft,
            KeyModifiers = down ? KeyModifiers.Alt : KeyModifiers.None,
        };

    private static KeyEventArgs Event(
        ulong sides,
        string? text,
        string? symbol,
        string? without,
        KeyModifiers held = KeyModifiers.None,
        Key key = Key.None,
        bool down = true
    ) =>
        new()
        {
            RoutedEvent = down ? InputElement.KeyDownEvent : InputElement.KeyUpEvent,
            Key = key,
            PhysicalKey = PhysicalKey.E,
            KeyText = text,
            KeySymbol = symbol,
            AlternateKeyText = without,
            KeyModifiers = held | KeyModifiers.Alt,
            PlatformKeyInfo = new PlatformKeyInfo(KnownPlatformKeyInfoFormats.MacOS)
            {
                Modifiers = sides,
            },
        };
}
