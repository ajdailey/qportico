using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Terminal.Engine;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>
/// A dead key on macOS, Option+E and then E, up to what the program gets. The events are those of the toolkit's
/// contract, so the test runs on every system.
/// </summary>
public sealed class DeadKeyTests : ITerminalEmulatorEvents, IDisposable
{
    private const string _optionDown = "\e[57443;3u";
    private const string _optionUp = "\e[57443;1:3u";

    private readonly TerminalFixture _fixture = new(new MacTraits());
    private readonly StringBuilder _sent = new();
    private readonly ITerminalEmulator _emulator;

    public DeadKeyTests()
    {
        _emulator = new EngineEmulatorFactory(new PictureBudget()).Create(
            new TerminalSize(20, 5),
            0,
            new TerminalColors(Frames.Text, Frames.Paper, Frames.Red, new Rgb[16]),
            this
        );
        _fixture.Input.Emulator = _emulator;
    }

    public void Dispose()
    {
        _emulator.Dispose();
        _fixture.Dispose();
    }

    /// <summary>
    /// The accented character belongs to no key, and neither E has an event. The plain E after it does, which
    /// shows that nothing of the dead key is left.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(0, "\u00e9e")]
    [InlineData(1, "\u00e9e")]
    [InlineData(2, "\u00e9e\e[101;1:3u")]
    [InlineData(4, "\u00e9e")]
    [InlineData(16, "\u00e9e")]
    [InlineData(8, "\e[57443;3u\u00e9\e[101u")]
    [InlineData(10, "\e[57443;3u\e[57443;1:3u\u00e9\e[101u\e[101;1:3u")]
    [InlineData(12, "\e[57443;3u\u00e9\e[101u")]
    [InlineData(24, "\e[57443;3u\e[0;;233u\e[101;;101u")]
    [InlineData(31, "\e[57443;3u\e[57443;1:3u\e[0;;233u\e[101;;101u\e[101;1:3u")]
    public void The_program_gets_the_composed_character_once(int flags, string sent)
    {
        // Whether the first E carries its accent, and whether the second one has an event at all.
        foreach (var accent in new[] { null, "", "\u00b4" })
        {
            foreach (var second in new[] { true, false })
            {
                Ask(flags);
                DeadE(accent);
                if (second)
                {
                    Key(InputElement.KeyDownEvent, "e");
                }
                Type("\u00e9");
                Key(InputElement.KeyUpEvent, null);
                PlainE();

                Assert.Equal(sent, Taken());
            }
        }
    }

    /// <summary>With a character that takes no accent, the system types both.</summary>
    [AvaloniaTheory]
    [InlineData(2, "\u00b4x")]
    [InlineData(8, _optionDown + "\u00b4x")]
    [InlineData(31, _optionDown + _optionUp + "\e[0;;180:120u")]
    public void An_accent_without_a_letter_is_text_too(int flags, string sent)
    {
        Ask(flags);
        DeadE("\u00b4");
        Key(InputElement.KeyDownEvent, "x", Avalonia.Input.Key.X, PhysicalKey.X);
        Type("\u00b4x");
        Key(InputElement.KeyUpEvent, null, Avalonia.Input.Key.X, PhysicalKey.X);

        Assert.Equal(sent, Taken());
    }

    /// <summary>Another window takes the focus between the two keys.</summary>
    [AvaloniaTheory]
    [InlineData(2, "")]
    [InlineData(31, _optionDown + _optionUp)]
    public void A_dead_key_that_is_left_sends_nothing(int flags, string sent)
    {
        Ask(flags);
        Option(InputElement.KeyDownEvent);
        Key(InputElement.KeyDownEvent, "\u00b4", held: KeyModifiers.Alt);
        _fixture.Terminal.Focusable = false;
        _fixture.Window.FocusManager!.Focus(null);
        Key(InputElement.KeyUpEvent, null);

        Assert.Equal(sent, Taken());
    }

    public void Input(ReadOnlyMemory<byte> input) =>
        _sent.Append(Encoding.UTF8.GetString(input.Span));

    public void Reply(ReadOnlyMemory<byte> reply) { }

    public void Title(string title) { }

    public void Bell() { }

    public void CopyRequested(TerminalCopyRequest request) { }

    public void TransferOffered(TransferDirection direction) { }

    private void Ask(int flags) => _emulator.Write(Encoding.ASCII.GetBytes($"\e[={flags}u"));

    private string Taken()
    {
        var sent = _sent.ToString();
        _sent.Clear();
        return sent;
    }

    private void DeadE(string? accent)
    {
        Option(InputElement.KeyDownEvent);
        Key(InputElement.KeyDownEvent, accent, held: KeyModifiers.Alt);
        Key(InputElement.KeyUpEvent, null, held: KeyModifiers.Alt);
        Option(InputElement.KeyUpEvent);
    }

    private void PlainE()
    {
        Key(InputElement.KeyDownEvent, "e");
        Type("e");
        Key(InputElement.KeyUpEvent, null);
    }

    private void Option(RoutedEvent<KeyEventArgs> happened) =>
        Key(
            happened,
            null,
            Avalonia.Input.Key.LeftAlt,
            PhysicalKey.AltLeft,
            happened == InputElement.KeyDownEvent ? KeyModifiers.None : KeyModifiers.Alt
        );

    private void Key(
        RoutedEvent<KeyEventArgs> happened,
        string? text,
        Key key = Avalonia.Input.Key.E,
        PhysicalKey place = PhysicalKey.E,
        KeyModifiers held = KeyModifiers.None
    ) =>
        _fixture.Terminal.RaiseEvent(
            new KeyEventArgs
            {
                RoutedEvent = happened,
                Key = key,
                PhysicalKey = place,
                KeyText = text,
                KeySymbol = text,
                KeyModifiers = held,
            }
        );

    private void Type(string text) =>
        _fixture.Terminal.RaiseEvent(
            new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text }
        );
}
