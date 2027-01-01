using Avalonia.Input;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>Gives key events as the systems do and records what the program gets.</summary>
public abstract class KeyEventCase
{
    private protected KeyEventCase() => Keys = Create(mac: false);

    private protected RecordingInput Input { get; } = new();

    private protected KeyInput Keys { get; }

    private protected KeyInput Create(bool mac) => new(Input, new KeyMapper(mac), mac);

    private protected bool Down(Key key, PhysicalKey place, string? text, KeyModifiers held = 0) =>
        Keys.Down(Event(key, place, text, held));

    private protected void Up(Key key, PhysicalKey place, KeyModifiers held = 0) =>
        Keys.Up(Event(key, place, null, held));

    private protected void Modifier(Key key, PhysicalKey place, KeyModifiers held) =>
        Keys.ModifierDown(Event(key, place, null, held));

    /// <summary>As the toolkit: the text comes after the key, unless the key was taken.</summary>
    private protected void Type(Key key, PhysicalKey place, string? text, KeyModifiers held = 0)
    {
        if (!Down(key, place, text, held))
        {
            Keys.Type(text!);
        }
    }

    private protected static KeyEventArgs Event(
        Key key,
        PhysicalKey place,
        string? text,
        KeyModifiers held,
        ulong state = 0,
        uint keySymbol = 0,
        string? symbol = null,
        string? layoutText = null,
        string format = KnownPlatformKeyInfoFormats.X11
    ) =>
        new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            PhysicalKey = place,
            KeyText = text,
            KeySymbol = symbol,
            AlternateKeyText = layoutText,
            KeyModifiers = held,
            PlatformKeyInfo = new PlatformKeyInfo(format)
            {
                Modifiers = state,
                VirtualKey = keySymbol,
            },
        };
}
