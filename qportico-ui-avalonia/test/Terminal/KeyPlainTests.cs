using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>What a key types without Shift, as the layout of the system tells it.</summary>
public sealed class KeyPlainTests
{
    private const KeyModifiers _ctrl = KeyModifiers.Control;
    private const KeyModifiers _alt = KeyModifiers.Alt;
    private const KeyModifiers _shift = KeyModifiers.Shift;

    public static TheoryData<string, KeyModifiers> Layouts =>
        new MatrixTheoryData<string, KeyModifiers>(
            ["Us", "German", "French", "Bepo", "Russian"],
            [0, _shift, _ctrl, _ctrl | _shift, _alt, _alt | _shift]
        );

    [AvaloniaTheory]
    [MemberData(nameof(Layouts))]
    public void Every_key_is_named_by_what_it_types_alone(string name, KeyModifiers held)
    {
        var layout = Named(name);
        var keys = new KeyMapper(mac: false, layout);
        Assert.All(layout.Places, place =>
        {
            var e = layout.Event(place, held);
            var press = keys.Press(e) ?? keys.Typed(e);

            Assert.Equal(layout.Types(place, shift: false), press?.Plain);
        });
    }

    /// <summary>A program that asks for no text learns the character only from the name of the key.</summary>
    [AvaloniaTheory]
    [InlineData(KeyModifiers.None)]
    [InlineData(_shift)]
    public void A_character_that_AltGr_types_is_its_own_name(KeyModifiers held)
    {
        var press = new KeyMapper(mac: false, KeyLayout.German).Typed(
            X11(PhysicalKey.Q, "@", held)
        );

        Assert.Equal(held == 0 ? "@" : null, press!.Value.Plain);
    }

    /// <summary>On X11 the event names only what Shift types.</summary>
    [AvaloniaFact]
    public void The_comma_key_is_the_one_that_types_a_comma()
    {
        Assert.Equal(CommandId.Preferences, Find(KeyLayout.Us, PhysicalKey.Comma));
        Assert.Equal(CommandId.Preferences, Find(KeyLayout.German, PhysicalKey.Comma));
        Assert.Equal(CommandId.Preferences, Find(KeyLayout.French, PhysicalKey.M));
        Assert.Equal(CommandId.Preferences, Find(KeyLayout.Russian, PhysicalKey.Comma));
        Assert.Equal(CommandId.Preferences, Find(KeyLayout.Bepo, PhysicalKey.G));
        // It types a semicolon with Shift on a German keyboard, and the French one alone.
        Assert.Null(Find(KeyLayout.French, PhysicalKey.Comma));
        Assert.Null(Find(KeyLayout.Us, PhysicalKey.Semicolon));
        Assert.Null(Find(KeyLayout.Bepo, PhysicalKey.Comma));

        static CommandId? Find(KeyLayout layout, PhysicalKey place) =>
            new KeyMapper(mac: false, layout).Stroke(
                X11(place, layout.Types(place, shift: true), _ctrl | _shift)
            )
                is { } stroke
                ? Keymap.Defaults(mac: false).Find(stroke)
                : null;
    }

    /// <summary>The keypad has digits, whatever the rest of the layout is.</summary>
    [AvaloniaFact]
    public void The_keypad_is_not_asked_for()
    {
        var layout = new FakeLayout();

        _ = new KeyMapper(mac: false, layout).Press(X11(PhysicalKey.NumPad1, "1", _ctrl));
        Assert.Equal(0, layout.Asked);
        _ = new KeyMapper(mac: false, layout).Press(X11(PhysicalKey.Digit1, "1", _ctrl));
        Assert.NotEqual(0, layout.Asked);
    }

    private static KeyLayout Named(string name) =>
        name switch
        {
            "Us" => KeyLayout.Us,
            "German" => KeyLayout.German,
            "French" => KeyLayout.French,
            "Bepo" => KeyLayout.Bepo,
            _ => KeyLayout.Russian,
        };

    private static KeyEventArgs X11(PhysicalKey place, string typed, KeyModifiers held) =>
        new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            PhysicalKey = place,
            KeyText = typed,
            KeySymbol = typed,
            AlternateKeyText = typed,
            KeyModifiers = held,
            PlatformKeyInfo = new PlatformKeyInfo(KnownPlatformKeyInfoFormats.X11),
        };

    private sealed class FakeLayout : Ui.Platform.IKeyboardLayout
    {
        internal int Asked { get; private set; }

        public Ui.Platform.KeySigns? Find(KeyEventArgs e)
        {
            Asked++;
            return null;
        }
    }
}
