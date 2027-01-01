using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.Core.Terminal;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>On the UI thread, because an event initializes the types of the toolkit.</summary>
public sealed class KeyMapperTests
{
    private const KeyModifiers _ctrl = KeyModifiers.Control;
    private const KeyModifiers _shift = KeyModifiers.Shift;
    private const KeyModifiers _alt = KeyModifiers.Alt;
    private const KeyModifiers _meta = KeyModifiers.Meta;

    /// <summary>Key, place, symbol, modifiers and the expected press; null for typed text.</summary>
    public static TheoryData<Key, PhysicalKey, string?, KeyModifiers, string?> Presses =>
        new()
        {
            { Key.C, PhysicalKey.C, "\u0003", _ctrl, "c Control" },
            { Key.C, PhysicalKey.C, "c", _ctrl, "c Control" },
            { Key.C, PhysicalKey.C, null, _ctrl, "c Control" },
            { Key.F, PhysicalKey.F, "f", _alt, "f Alt" },
            { Key.F, PhysicalKey.F, "F", _alt | _shift, "F Shift, Alt" },
            { Key.F, PhysicalKey.F, "f", _ctrl | _alt, "f Alt, Control" },
            { Key.OemMinus, PhysicalKey.Minus, "_", _ctrl | _shift, "_ Shift, Control" },
            { Key.OemMinus, PhysicalKey.Minus, null, _ctrl | _shift, "_ Shift, Control" },
            { Key.Space, PhysicalKey.Space, " ", _ctrl, "  Control" },
            // A Russian layout: Ctrl+C is the key in the place of C.
            { Key.None, PhysicalKey.C, "\u0441", _ctrl, "c Control" },
            // Alt keeps the character of the layout.
            { Key.None, PhysicalKey.C, "\u0441", _alt, "\u0441 Alt" },
            { Key.F, PhysicalKey.F, "f", KeyModifiers.None, null },
            { Key.F, PhysicalKey.F, "F", _shift, null },
            // AltGr+Q on a German layout.
            { Key.Q, PhysicalKey.Q, "@", _ctrl | _alt, null },
            { Key.Tab, PhysicalKey.Tab, "\t", KeyModifiers.None, "Tab" },
            { Key.Tab, PhysicalKey.Tab, "\t", _shift, "Tab Shift" },
            { Key.F10, PhysicalKey.F10, null, KeyModifiers.None, "F10" },
            { Key.F10, PhysicalKey.F10, null, _shift, "F10 Shift" },
            { Key.F4, PhysicalKey.F4, null, KeyModifiers.None, "F4" },
            // The system's.
            { Key.F4, PhysicalKey.F4, null, _alt, null },
            { Key.Space, PhysicalKey.Space, " ", _alt, null },
            { Key.D, PhysicalKey.D, "d", _meta, null },
        };

    [AvaloniaTheory]
    [MemberData(nameof(Presses))]
    public void A_key_goes_to_the_program_or_types(
        Key key,
        PhysicalKey place,
        string? symbol,
        KeyModifiers held,
        string? expected
    )
    {
        var press = new KeyMapper(mac: false).Press(Event(key, place, symbol, held));

        Assert.Equal(expected, press is { } known ? Text(known) : null);
    }

    /// <summary>What the key types without Shift; null where the layout does not tell.</summary>
    [AvaloniaTheory]
    [InlineData(Key.C, PhysicalKey.C, "\u0003", _ctrl, "c")]
    [InlineData(Key.C, PhysicalKey.C, "\u0003", _ctrl | _shift, "c")]
    [InlineData(Key.F, PhysicalKey.F, "F", _alt | _shift, "f")]
    [InlineData(Key.None, PhysicalKey.C, "\u0421", _alt | _shift, "\u0441")]
    [InlineData(Key.OemPlus, PhysicalKey.Equal, "+", _alt | _shift, "=")]
    [InlineData(Key.Space, PhysicalKey.Space, " ", _ctrl | _shift, " ")]
    // Shift+7 on a German layout.
    [InlineData(Key.D7, PhysicalKey.Digit7, "/", _alt | _shift, "7")]
    // Shift+minus on a German layout.
    [InlineData(Key.OemMinus, PhysicalKey.Slash, "_", _alt | _shift, null)]
    // Shift+1 on a French layout, which types the sign alone.
    [InlineData(Key.D1, PhysicalKey.Digit1, "1", _alt | _shift, null)]
    public void A_key_for_the_program_has_its_plain_character(
        Key key,
        PhysicalKey place,
        string symbol,
        KeyModifiers held,
        string? plain
    ) =>
        Assert.Equal(
            plain,
            new KeyMapper(mac: false).Press(Event(key, place, symbol, held))!.Value.Plain
        );

    [AvaloniaFact]
    public void On_macOS_Option_types_and_Cmd_is_not_for_the_program()
    {
        var keys = new KeyMapper(mac: true);

        Assert.Null(keys.Press(Event(Key.F, PhysicalKey.F, "\u0192", _alt)));
        Assert.Null(keys.Press(Event(Key.C, PhysicalKey.C, "c", _meta)));
        Assert.Equal(
            "Left Alt",
            Text(keys.Press(Event(Key.Left, PhysicalKey.ArrowLeft, null, _alt))!.Value)
        );
        Assert.Equal("c Control", Text(keys.Press(Event(Key.C, PhysicalKey.C, "c", _ctrl))!.Value));
    }

    /// <summary>Key, place, symbol, Shift and the command.</summary>
    public static TheoryData<Key, PhysicalKey, string?, bool, CommandId?> Shortcuts =>
        new()
        {
            { Key.OemPlus, PhysicalKey.Equal, "=", false, CommandId.ZoomIn },
            { Key.OemPlus, PhysicalKey.Equal, "+", true, CommandId.ZoomIn },
            { Key.OemPlus, PhysicalKey.Equal, null, false, CommandId.ZoomIn },
            // Plus has a key of its own on a German layout.
            { Key.OemPlus, PhysicalKey.BracketRight, "+", false, CommandId.ZoomIn },
            { Key.Add, PhysicalKey.NumPadAdd, "+", false, CommandId.ZoomIn },
            { Key.OemMinus, PhysicalKey.Minus, "-", false, CommandId.ZoomOut },
            { Key.OemMinus, PhysicalKey.Minus, "_", true, null },
            { Key.OemMinus, PhysicalKey.Minus, null, true, null },
            { Key.Subtract, PhysicalKey.NumPadSubtract, "-", false, CommandId.ZoomOut },
            { Key.D0, PhysicalKey.Digit0, "0", false, CommandId.ZoomReset },
            { Key.D0, PhysicalKey.Digit0, ")", true, null },
            // The comma without Shift is for the program.
            { Key.OemComma, PhysicalKey.Comma, ",", false, null },
            { Key.OemComma, PhysicalKey.M, null, false, null },
            // X11: US, German, French, Hungarian, Canadian French, Russian, and a German key from an input method.
            { Key.OemComma, PhysicalKey.Comma, "<", true, CommandId.Preferences },
            { Key.OemSemicolon, PhysicalKey.Comma, ";", true, CommandId.Preferences },
            { Key.OemQuestion, PhysicalKey.M, "?", true, CommandId.Preferences },
            { Key.OemQuestion, PhysicalKey.Comma, "?", true, CommandId.Preferences },
            { Key.OemQuotes, PhysicalKey.Comma, "'", true, CommandId.Preferences },
            { Key.OemComma, PhysicalKey.Comma, "\u0411", true, CommandId.Preferences },
            { Key.OemSemicolon, PhysicalKey.None, ";", true, CommandId.Preferences },
            // Windows, with and without a character.
            { Key.OemComma, PhysicalKey.Comma, null, true, CommandId.Preferences },
            { Key.OemComma, PhysicalKey.M, null, true, CommandId.Preferences },
            // Keys beside it: US slash, semicolon and M, and the French one in the place of the US comma.
            { Key.OemQuestion, PhysicalKey.Slash, "?", true, null },
            { Key.OemSemicolon, PhysicalKey.Semicolon, ":", true, null },
            { Key.M, PhysicalKey.M, "M", true, null },
            { Key.OemPeriod, PhysicalKey.Comma, ".", true, null },
            { Key.OemSemicolon, PhysicalKey.Comma, ";", false, null },
            { Key.C, PhysicalKey.C, "C", true, CommandId.Copy },
            { Key.C, PhysicalKey.C, "\u0003", true, CommandId.Copy },
            { Key.None, PhysicalKey.C, "\u0421", true, CommandId.Copy },
            { Key.C, PhysicalKey.C, "c", false, null },
            { Key.PageDown, PhysicalKey.PageDown, null, false, CommandId.NextTab },
            { Key.PageDown, PhysicalKey.PageDown, null, true, null },
        };

    [AvaloniaTheory]
    [MemberData(nameof(Shortcuts))]
    public void A_shortcut_is_the_character_typed_with_Ctrl(
        Key key,
        PhysicalKey place,
        string? symbol,
        bool shift,
        CommandId? expected
    )
    {
        var held = _ctrl | (shift ? _shift : 0);

        Assert.Equal(expected, Find(mac: false, Event(key, place, symbol, held)));
        Assert.Null(Find(mac: false, Event(key, place, symbol, held | _alt)));
        Assert.Null(Find(mac: true, Event(key, place, symbol, held)));
    }

    [AvaloniaFact]
    public void On_macOS_Cmd_and_the_comma_open_the_preferences()
    {
        var comma = Event(Key.OemComma, PhysicalKey.Comma, ",", _meta);
        Assert.Equal(CommandId.Preferences, Find(mac: true, comma));
        var shifted = Event(Key.OemComma, PhysicalKey.Comma, "<", _meta | _shift);
        Assert.Null(Find(mac: true, shifted));
    }

    /// <summary>The program gets it, as the comma with Ctrl.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Comma, ",")]
    [InlineData(PhysicalKey.Comma, null)]
    public void Ctrl_and_the_comma_go_to_the_program(PhysicalKey place, string? symbol)
    {
        var press = new KeyMapper(mac: false).Press(Event(Key.OemComma, place, symbol, _ctrl));

        Assert.Equal(", Control", Text(press!.Value));
    }

    [AvaloniaFact]
    public void On_macOS_the_modifier_is_Cmd_and_letters_need_no_Shift() =>
        Assert.Equal(CommandId.Copy, Find(mac: true, Event(Key.C, PhysicalKey.C, "c", _meta)));

    private static CommandId? Find(bool mac, KeyEventArgs e) =>
        new KeyMapper(mac).Stroke(e) is { } stroke ? Keymap.Defaults(mac).Find(stroke) : null;

    private static string Text(TerminalKeyPress press) =>
        (press.Character ?? press.Key.ToString())
        + (press.Modifiers == TerminalModifiers.None ? "" : $" {press.Modifiers}");

    private static KeyEventArgs Event(
        Key key,
        PhysicalKey place,
        string? symbol,
        KeyModifiers held
    ) =>
        new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            PhysicalKey = place,
            KeySymbol = symbol,
            KeyModifiers = held,
        };
}
