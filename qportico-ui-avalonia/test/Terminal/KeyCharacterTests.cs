using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>The characters of a key, and the keys of the keypad, from events as the systems give them.</summary>
public sealed class KeyCharacterTests : KeyEventCase
{
    private const KeyModifiers _ctrl = KeyModifiers.Control;
    private const KeyModifiers _shift = KeyModifiers.Shift;
    private const KeyModifiers _meta = KeyModifiers.Meta;

    /// <summary>What a key types without modifiers, and in the same place on a US keyboard.</summary>
    [AvaloniaTheory]
    [InlineData(Key.Q, PhysicalKey.Q, "\u0439", KeyModifiers.None, "\u0439", "q")]
    [InlineData(Key.Q, PhysicalKey.Q, "\u0419", _shift, "\u0439", "q")]
    [InlineData(Key.A, PhysicalKey.Q, "a", KeyModifiers.None, "a", "q")]
    [InlineData(Key.D7, PhysicalKey.Digit7, "/", _shift, "7", "7")]
    [InlineData(Key.OemPeriod, PhysicalKey.IntlBackslash, ">", _shift, null, "\\")]
    public void A_typed_key_has_its_plain_and_its_US_character(
        Key key,
        PhysicalKey place,
        string text,
        KeyModifiers held,
        string? plain,
        string us
    )
    {
        Type(key, place, text, held);

        var press = Input.Presses[0];
        Assert.Equal((text, plain, us), (press.Text, press.Plain, press.Base));
    }

    /// <summary>Caps Lock makes the letter large without Shift.</summary>
    [AvaloniaFact]
    public void The_plain_character_of_a_letter_is_small()
    {
        Keys.Down(Event(Key.A, PhysicalKey.A, "A", 0, 2));
        Keys.Type("A");

        Assert.Equal(("A", "a"), (Input.Presses[0].Text, Input.Presses[0].Plain));
    }

    /// <summary>Ctrl+C on a Russian layout sends the control code, but the key has its own character.</summary>
    [AvaloniaFact]
    public void Ctrl_with_a_letter_of_another_script_has_both()
    {
        var e = Event(
            Key.C,
            PhysicalKey.C,
            "\u0441",
            _ctrl,
            layoutText: "\u0441",
            symbol: "\u0441"
        );

        Assert.True(Keys.Down(e));

        var press = Input.Presses[0];
        Assert.Equal(("c", "\u0441", "c"), (press.Character, press.Plain, press.Base));
    }

    [AvaloniaTheory]
    [InlineData(Key.NumPad1, PhysicalKey.NumPad1, "1", "press 1")]
    [InlineData(Key.End, PhysicalKey.NumPad1, null, "press End")]
    [InlineData(Key.Clear, PhysicalKey.NumPad5, null, "press KeypadBegin")]
    [InlineData(Key.Enter, PhysicalKey.NumPadEnter, "\r", "press Enter")]
    [InlineData(Key.Add, PhysicalKey.NumPadAdd, "+", "press +")]
    public void A_key_of_the_keypad_says_so(Key key, PhysicalKey place, string? text, string sent)
    {
        Type(key, place, text);

        Assert.Equal(sent, Input.Calls[0]);
        Assert.True(Input.Presses[0].OnKeypad);
    }

    [AvaloniaFact]
    public void The_same_keys_elsewhere_are_not_on_the_keypad()
    {
        Down(Key.End, PhysicalKey.End, null);
        Type(Key.D1, PhysicalKey.Digit1, "1");
        Assert.False(Down(Key.Clear, PhysicalKey.NumPadClear, null));

        Assert.Equal(["press End", "press 1"], Input.Calls);
        Assert.All(Input.Presses, press => Assert.False(press.OnKeypad));
    }

    [AvaloniaFact]
    public void With_the_Windows_key_a_key_still_types_and_a_named_key_says_so()
    {
        Type(Key.A, PhysicalKey.A, "a", _meta);
        Down(Key.Up, PhysicalKey.ArrowUp, null, _meta);

        Assert.Equal(
            ["Press Character Super", "Press Up Super"],
            Input.Presses.Select(press => press.ToString())
        );
    }
}
