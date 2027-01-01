using Avalonia.Input;
using QPortico.App.Command;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>Translates key events for the shortcuts and for the program in a terminal.</summary>
/// <param name="mac">
/// True where Cmd is the modifier of the shortcuts and Option types characters.
/// </param>
internal sealed class KeyMapper(bool mac)
{
    private const KeyModifiers _altGr = KeyModifiers.Control | KeyModifiers.Alt;

    /// <summary>The modifier of the shortcuts.</summary>
    internal KeyModifiers Command => mac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>
    /// True when the left Option key works as Alt on macOS. The right one types characters either way.
    /// </summary>
    internal bool LeftOptionAsAlt { get; set; }

    /// <summary>Translates the modifiers a program sees.</summary>
    /// <param name="modifiers">The modifiers held.</param>
    internal static TerminalModifiers Modifiers(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Shift) ? TerminalModifiers.Shift : 0)
        | (modifiers.HasFlag(KeyModifiers.Alt) ? TerminalModifiers.Alt : 0)
        | (modifiers.HasFlag(KeyModifiers.Control) ? TerminalModifiers.Control : 0);

    /// <summary>
    /// Returns the stroke of a shortcut, or null for a key that cannot be one. A character counts as
    /// typed, so <c>+</c> is itself wherever the layout has it.
    /// </summary>
    /// <param name="e">The event.</param>
    internal KeyStroke? Stroke(KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if ((e.KeyModifiers & ~KeyModifiers.Shift) != Command)
        {
            return null;
        }
        return e.Key switch
        {
            Key.Add => new KeyStroke(StrokeKey.KeypadPlus, shift),
            Key.Subtract => new KeyStroke(StrokeKey.KeypadMinus, shift),
            Key.PageDown => new KeyStroke(StrokeKey.PageDown, shift),
            Key.PageUp => new KeyStroke(StrokeKey.PageUp, shift),
            _ when shift && IsCommaKey(e) => new KeyStroke(StrokeKey.Comma, Shift: true),
            _ => e.KeySymbol switch
            {
                "," when !shift => new KeyStroke(StrokeKey.Comma),
                "=" => new KeyStroke(StrokeKey.Equal),
                "+" => new KeyStroke(StrokeKey.Plus),
                "-" when !shift => new KeyStroke(StrokeKey.Minus),
                "0" => new KeyStroke(StrokeKey.Zero),
                _ => Unnamed(e, shift),
            },
        };
    }

    /// <summary>
    /// Returns the key press for the program, or null for a key that types, which arrives as text,
    /// and for a key of the system.
    /// </summary>
    /// <param name="e">The event.</param>
    internal TerminalKeyPress? Press(KeyEventArgs e)
    {
        var held = e.KeyModifiers;
        if (IsSystem(e))
        {
            return null;
        }
        var modifiers = KeyState.Held(e);
        if (KeyNames.Find(e) is { } key)
        {
            return new TerminalKeyPress(key, modifiers) { OnKeypad = KeyNames.IsOnKeypad(e) };
        }
        var control = held.HasFlag(KeyModifiers.Control);
        var alt = held.HasFlag(KeyModifiers.Alt);
        var option = mac && LeftOptionAsAlt && KeyState.IsLeftOption(e);
        if (!option && (control ? IsAltGrText(e) : !alt || mac))
        {
            return null;
        }
        return (option ? WithoutOption(e, control) : Character(e, control)) is { } character
            ? new TerminalKeyPress(TerminalKey.Character, modifiers, character, Plain(e, character))
            {
                Base = UsKey(e),
                OnKeypad = KeyNames.IsOnKeypad(e),
            }
            : null;
    }

    /// <summary>
    /// Returns the press of a key that types, or null for a key that does not and for a key of the system. The
    /// modifiers that chose the character are left out: AltGr, and Option on macOS.
    /// </summary>
    /// <param name="e">The event, for which <see cref="Press"/> returned null.</param>
    internal TerminalKeyPress? Typed(KeyEventArgs e)
    {
        if (IsSystem(e) || Printable(e.KeyText ?? e.KeySymbol) is not { } text)
        {
            return null;
        }
        const TerminalModifiers Chosen = TerminalModifiers.Control | TerminalModifiers.Alt;
        var modifiers = KeyState.Held(e);
        return new TerminalKeyPress(
            TerminalKey.Character,
            modifiers & ~Chosen,
            text,
            Plain(e, text)
        )
        {
            Text = text,
            Base = UsKey(e),
            OnKeypad = KeyNames.IsOnKeypad(e),
        };
    }

    /// <summary>
    /// Reports whether the system takes a key: Cmd on macOS. Windows closes the window with Alt+F4 and opens
    /// its menu with Alt+Space.
    /// </summary>
    private bool IsSystem(KeyEventArgs e) =>
        mac
            ? e.KeyModifiers.HasFlag(KeyModifiers.Meta)
            : e.KeyModifiers == KeyModifiers.Alt && e.Key is (Key.F4 or Key.Space);

    /// <summary>Names a key by its place where the system names no character with Ctrl held.</summary>
    private static KeyStroke? Unnamed(KeyEventArgs e, bool shift) =>
        Letter(e) switch
        {
            Key.A => new KeyStroke(StrokeKey.A, shift),
            Key.C => new KeyStroke(StrokeKey.C, shift),
            Key.J => new KeyStroke(StrokeKey.J, shift),
            Key.N => new KeyStroke(StrokeKey.N, shift),
            Key.Q => new KeyStroke(StrokeKey.Q, shift),
            Key.V => new KeyStroke(StrokeKey.V, shift),
            Key.W => new KeyStroke(StrokeKey.W, shift),
            Key.OemComma => new KeyStroke(StrokeKey.Comma),
            Key.OemPlus => new KeyStroke(shift ? StrokeKey.Plus : StrokeKey.Equal),
            Key.OemMinus when !shift => new KeyStroke(StrokeKey.Minus),
            Key.D0 when !shift => new KeyStroke(StrokeKey.Zero),
            _ => null,
        };

    /// <summary>
    /// Reports whether a key pressed with Shift types a comma without it. Windows names the key so. X11 tells only the
    /// character that Shift types: <c>&lt;</c> on a US keyboard, <c>;</c> on a German one and most others, <c>?</c> on a
    /// French one, where the key has the place of the US M. An input method can leave out the place.
    /// </summary>
    private static bool IsCommaKey(KeyEventArgs e) =>
        e.Key == Key.OemComma
        || e.KeySymbol == ";"
        || (e.KeySymbol == "?" && e.PhysicalKey is PhysicalKey.M or PhysicalKey.Comma)
        // Another script, or a sign of its own. On a French keyboard the key in the place of the US comma types a dot.
        || (
            e.PhysicalKey == PhysicalKey.Comma
            && e.Key is not (>= Key.A and <= Key.Z or Key.OemPeriod)
        );

    /// <summary>
    /// Returns the letter key; on a layout of another script, the one in its place on a US keyboard.
    /// </summary>
    private static Key Letter(KeyEventArgs e) =>
        e.Key is (>= Key.A and <= Key.Z) || e.KeySymbol is [> ' ' and < '\u007f']
            ? e.Key
            : e.PhysicalKey.ToQwertyKey();

    /// <summary>
    /// Reports whether Ctrl+Alt is the AltGr of Windows: the key then types another character than
    /// alone. X11 reports the same letter for a real Ctrl+Alt.
    /// </summary>
    private static bool IsAltGrText(KeyEventArgs e) =>
        e.KeyModifiers.HasFlag(_altGr)
        && e.KeySymbol is { Length: > 0 } symbol
        && !char.IsControl(symbol[0])
        && !(
            e.Key is >= Key.A and <= Key.Z
            && symbol.Length == 1
            && char.ToUpperInvariant(symbol[0]) == 'A' + (e.Key - Key.A)
        )
        && symbol != e.PhysicalKey.ToQwertyKeySymbol(e.KeyModifiers.HasFlag(KeyModifiers.Shift));

    /// <summary>
    /// Returns what a key types without any modifier. The system does not tell it for a sign typed with Shift,
    /// so it is known only for a digit key and where the key has the signs of a US keyboard.
    /// </summary>
    private static string? Plain(KeyEventArgs e, string character)
    {
        // With Ctrl, the character can be that of the US key.
        var typed = Printable(e.AlternateKeyText) ?? character;
        var lower = typed.ToLowerInvariant();
        return !e.KeyModifiers.HasFlag(KeyModifiers.Shift) || lower != typed ? lower
            : e.PhysicalKey.ToQwertyKeySymbol(true) == typed ? e.PhysicalKey.ToQwertyKeySymbol()
            : !char.IsAsciiDigit(typed[0]) && e.Key is >= Key.D0 and <= Key.D9 ? $"{e.Key - Key.D0}"
            : null;
    }

    private static string? UsKey(KeyEventArgs e) => Printable(e.PhysicalKey.ToQwertyKeySymbol());

    private static string? Printable(string? text) =>
        string.IsNullOrEmpty(text) || char.IsControl(text[0]) ? null : text;

    /// <summary>
    /// Returns what a key of macOS types without Ctrl and Option. The other values of the event are those with
    /// Option, the name of the key too.
    /// </summary>
    private static string? WithoutOption(KeyEventArgs e, bool control) =>
        Printable(e.AlternateKeyText) is { } typed && (!control || char.IsAscii(typed[0]))
            ? typed
            : e.PhysicalKey.ToQwertyKeySymbol(e.KeyModifiers.HasFlag(KeyModifiers.Shift));

    /// <summary>Returns what a key types without Ctrl and Alt.</summary>
    private static string? Character(KeyEventArgs e, bool control)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (!control && e.KeySymbol is { Length: > 0 } typed && !char.IsControl(typed[0]))
        {
            return typed;
        }
        if (e.Key is >= Key.A and <= Key.Z)
        {
            return ((char)((shift ? 'A' : 'a') + (e.Key - Key.A))).ToString();
        }
        // The control codes are those of the ASCII characters, so another script takes the US key.
        return e.KeySymbol is [>= ' ' and < '\u007f'] symbol
            ? symbol
            : e.PhysicalKey.ToQwertyKeySymbol(shift);
    }
}
