using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.Core.Terminal;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>Every writing key with Ctrl and with Alt, as Windows reports it on a layout.</summary>
public sealed class KeyLayoutTests
{
    private const KeyModifiers _ctrl = KeyModifiers.Control;
    private const KeyModifiers _alt = KeyModifiers.Alt;
    private const KeyModifiers _shift = KeyModifiers.Shift;

    public static TheoryData<string, KeyModifiers> Layouts =>
        new MatrixTheoryData<string, KeyModifiers>(
            [
                nameof(KeyLayout.Us),
                nameof(KeyLayout.German),
                nameof(KeyLayout.French),
                nameof(KeyLayout.Bepo),
            ],
            [0, _shift]
        );

    [AvaloniaTheory]
    [MemberData(nameof(Layouts))]
    public void With_Ctrl_a_key_is_the_ASCII_character_it_types(string name, KeyModifiers shift)
    {
        var layout = Named(name);
        foreach (var place in layout.Places)
        {
            var typed = layout.Types(place, shift != 0);

            var sent = Press(layout, place, _ctrl | shift)?.Character;

            if (char.IsAscii(typed[0]))
            {
                Assert.Equal((place, typed), (place, sent));
            }
            else
            {
                // The code of a letter could end a line or a program.
                Assert.False(sent is [var each] && char.IsAsciiLetter(each), $"{place}: {sent}");
            }
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(Layouts))]
    public void With_Alt_a_key_is_what_it_types(string name, KeyModifiers shift)
    {
        var layout = Named(name);

        Assert.All(layout.Places, place =>
            Assert.Equal(
                layout.Types(place, shift != 0),
                Press(layout, place, _alt | shift)?.Character
            )
        );
    }

    /// <summary>The code of M is that of Enter.</summary>
    [AvaloniaFact]
    public void The_French_comma_key_is_no_M()
    {
        var press = Press(KeyLayout.French, PhysicalKey.M, _ctrl)!.Value;

        Assert.Equal((",", ",", "m"), (press.Character, press.Plain, press.Base));
    }

    /// <summary>Ctrl+C has to work without changing the layout.</summary>
    [AvaloniaFact]
    public void Letters_of_another_script_are_the_US_ones()
    {
        var layout = KeyLayout.Russian;

        Assert.All(layout.Places, place =>
        {
            var typed = layout.Types(place, shift: false);
            Assert.Equal(
                char.IsAscii(typed[0]) ? typed : place.ToQwertyKeySymbol(),
                Press(layout, place, _ctrl)?.Character
            );
        });
    }

    /// <summary>A key whose character the system does not tell.</summary>
    [AvaloniaFact]
    public void An_unknown_key_in_the_place_of_a_letter_sends_nothing()
    {
        Assert.Null(Press(X11(Key.None, PhysicalKey.M, null)));
        Assert.Equal("[", Press(X11(Key.None, PhysicalKey.BracketLeft, null)));
    }

    /// <summary>X11 names such a key by its place, and gives no symbol for some signs.</summary>
    [AvaloniaFact]
    public void On_X11_an_accented_letter_is_not_the_letter_of_its_place()
    {
        var accented = X11(Key.W, PhysicalKey.W, "\u00e9");

        Assert.Equal("\u00e9", Press(accented));
        Assert.Null(new KeyMapper(mac: false).Stroke(accented));
        Assert.Equal("$", Press(X11(Key.W, PhysicalKey.W, "$")));
        Assert.Equal("w", Press(X11(Key.W, PhysicalKey.W, "\u0446")));
        Assert.Equal("(", Press(X11(Key.D5, PhysicalKey.Digit5, "(")));
        // A parenthesis in the place of the US minus.
        Assert.Null(new KeyMapper(mac: false).Stroke(X11(Key.OemMinus, PhysicalKey.Minus, ")")));
    }

    /// <summary>The same rule for what macOS reports: the left Option key as Alt, with Ctrl.</summary>
    [AvaloniaFact]
    public void On_macOS_a_sign_in_the_place_of_a_letter_is_no_letter()
    {
        var keys = new KeyMapper(mac: true) { LeftOptionAsAlt = true };

        Assert.Equal(",", Press(","));
        Assert.Equal("é", Press("é"));
        Assert.Equal("m", Press("ь"));

        string? Press(string typed) =>
            keys.Press(
                new()
                {
                    RoutedEvent = InputElement.KeyDownEvent,
                    PhysicalKey = PhysicalKey.M,
                    KeySymbol = "∞",
                    AlternateKeyText = typed,
                    KeyModifiers = _ctrl | _alt,
                }
            )?.Character;
    }

    [AvaloniaFact]
    public void Shortcuts_follow_the_character_of_the_layout()
    {
        // The digit 6 types the minus. The key in its US place types a parenthesis.
        Assert.Equal(CommandId.ZoomOut, Find(KeyLayout.French, PhysicalKey.Digit6, _ctrl));
        Assert.Null(Find(KeyLayout.French, PhysicalKey.Minus, _ctrl));
        Assert.Equal(CommandId.ZoomIn, Find(KeyLayout.French, PhysicalKey.Equal, _ctrl));
        Assert.Equal(CommandId.ZoomReset, Find(KeyLayout.French, PhysicalKey.Digit0, _ctrl));
        Assert.Equal(CommandId.Preferences, Find(KeyLayout.French, PhysicalKey.M, _ctrl | _shift));
        Assert.Null(Find(KeyLayout.French, PhysicalKey.Comma, _ctrl | _shift));
        Assert.Equal(
            CommandId.Preferences,
            Find(KeyLayout.German, PhysicalKey.Comma, _ctrl | _shift)
        );
        Assert.Equal(CommandId.ZoomIn, Find(KeyLayout.German, PhysicalKey.BracketRight, _ctrl));
        Assert.Equal(CommandId.ZoomOut, Find(KeyLayout.German, PhysicalKey.Slash, _ctrl));
        // The sharp s and the acute accent, in the places of the US minus and equal sign. The program gets them.
        Assert.Null(Find(KeyLayout.German, PhysicalKey.Minus, _ctrl));
        Assert.Null(Find(KeyLayout.German, PhysicalKey.Equal, _ctrl));
        Assert.NotNull(Press(KeyLayout.German, PhysicalKey.Minus, _ctrl));
        Assert.Equal(CommandId.Copy, Find(KeyLayout.Russian, PhysicalKey.C, _ctrl | _shift));
        // An accented letter in the place of the W, which would close the tab.
        Assert.Null(Find(KeyLayout.Bepo, PhysicalKey.W, _ctrl | _shift));
    }

    private static KeyLayout Named(string name) =>
        name switch
        {
            nameof(KeyLayout.Us) => KeyLayout.Us,
            nameof(KeyLayout.German) => KeyLayout.German,
            nameof(KeyLayout.French) => KeyLayout.French,
            _ => KeyLayout.Bepo,
        };

    private static TerminalKeyPress? Press(
        KeyLayout layout,
        PhysicalKey place,
        KeyModifiers held
    ) => new KeyMapper(mac: false).Press(layout.Event(place, held));

    private static string? Press(KeyEventArgs e) => new KeyMapper(mac: false).Press(e)?.Character;

    private static KeyEventArgs X11(Key key, PhysicalKey place, string? typed) =>
        new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            PhysicalKey = place,
            AlternateKeyText = typed,
            KeyModifiers = _ctrl,
            PlatformKeyInfo = new PlatformKeyInfo(KnownPlatformKeyInfoFormats.X11),
        };

    private static CommandId? Find(KeyLayout layout, PhysicalKey place, KeyModifiers held) =>
        new KeyMapper(mac: false, layout).Stroke(layout.Event(place, held)) is { } stroke
            ? Keymap.Defaults(mac: false).Find(stroke)
            : null;
}
