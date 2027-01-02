using Avalonia.Input;
using QPortico.App.Command;
using QPortico.Core.Terminal;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Terminal;

/// <summary>Translates key events for the shortcuts and for the program in a terminal.</summary>
/// <param name="mac">
/// True where Cmd is the modifier of the shortcuts and Option types characters.
/// </param>
/// <param name="layout">Tells what the keys type; null for the layout of the system.</param>
internal sealed class KeyMapper(bool mac, IKeyboardLayout? layout = null)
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
        var typed = OnLayout(e);
        return e.Key switch
        {
            Key.Add => new KeyStroke(StrokeKey.KeypadPlus, shift),
            Key.Subtract => new KeyStroke(StrokeKey.KeypadMinus, shift),
            Key.PageDown => new KeyStroke(StrokeKey.PageDown, shift),
            Key.PageUp => new KeyStroke(StrokeKey.PageUp, shift),
            _ when shift && IsCommaKey(e) => new KeyStroke(StrokeKey.Comma, Shift: true),
            _ => typed switch
            {
                "," when !shift => new KeyStroke(StrokeKey.Comma),
                "=" => new KeyStroke(StrokeKey.Equal),
                "+" => new KeyStroke(StrokeKey.Plus),
                "-" when !shift => new KeyStroke(StrokeKey.Minus),
                "0" => new KeyStroke(StrokeKey.Zero),
                // Another sign, whatever the US key in its place has.
                [> ' ' and < '\u007f'] when !char.IsAsciiLetter(typed[0]) => null,
                _ => Unnamed(e, typed, shift),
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

    /// <summary>
    /// Names a letter key, and by its place a key whose character is unknown or of another script. A sign such as the sharp
    /// s does not zoom in the place of the US minus.
    /// </summary>
    private static KeyStroke? Unnamed(KeyEventArgs e, string? typed, bool shift) =>
        Letter(e) switch
        {
            Key.OemComma
            or Key.OemPlus
            or Key.OemMinus when typed is not null && !KeyScript.IsOther(typed) => null,
            Key.A => new KeyStroke(StrokeKey.A, shift),
            Key.B => new KeyStroke(StrokeKey.B, shift),
            Key.C => new KeyStroke(StrokeKey.C, shift),
            Key.J => new KeyStroke(StrokeKey.J, shift),
            Key.N => new KeyStroke(StrokeKey.N, shift),
            Key.O => new KeyStroke(StrokeKey.O, shift),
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
    /// Reports whether a key pressed with Shift types a comma without it; on a layout of another script, whether it is in
    /// the place of the US comma. Without the layout, Windows names the key so, and X11 tells only the character that Shift
    /// types: <c>&lt;</c> on a US keyboard, <c>;</c> on a German one and most others, <c>?</c> on a
    /// French one, where the key has the place of the US M. An input method can leave out the place.
    /// </summary>
    private bool IsCommaKey(KeyEventArgs e) =>
        Signs(e) is { Alone: var alone }
            ? alone == "," || (e.PhysicalKey == PhysicalKey.Comma && KeyScript.IsOther(alone))
            : LooksLikeCommaKey(e);

    private static bool LooksLikeCommaKey(KeyEventArgs e) =>
        e.Key == Key.OemComma
        || e.KeySymbol == ";"
        || (e.KeySymbol == "?" && e.PhysicalKey is PhysicalKey.M or PhysicalKey.Comma)
        // Another script, or a sign of its own. On a French keyboard the key in the place of the US comma types a dot.
        || (
            e.PhysicalKey == PhysicalKey.Comma
            && e.Key is not (>= Key.A and <= Key.Z or Key.OemPeriod)
        );

    /// <summary>
    /// Returns the letter key; on a layout of another script, the one in its place on a US keyboard. A Latin letter with
    /// an accent is none.
    /// </summary>
    private static Key Letter(KeyEventArgs e)
    {
        var typed = OnLayout(e);
        if (IsLetter(e, typed) || typed is [> ' ' and < '\u007f'])
        {
            return e.Key;
        }
        var place = e.PhysicalKey.ToQwertyKey();
        return place is >= Key.A and <= Key.Z && typed is not null && !KeyScript.IsOther(typed)
            ? Key.None
            : place;
    }

    /// <summary>
    /// Reports whether the name of a key is the letter that it types. X11 and macOS name a key by its place on a US
    /// keyboard when it types a letter with an accent, or a sign they have no name for.
    /// </summary>
    private static bool IsLetter(KeyEventArgs e, string? typed) =>
        e.Key is >= Key.A and <= Key.Z
        && (
            typed is null
            || char.IsAsciiLetter(typed[0])
            || KeyScript.IsOther(typed)
            || (KeyState.IsWindows(e) && !char.IsAscii(typed[0]))
        );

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
    /// Returns what a key types without any modifier, and the character itself when AltGr or Option chose it. Without the
    /// layout it is known for a sign typed with Shift only on a digit key and where the key has the signs of a US keyboard.
    /// </summary>
    private string? Plain(KeyEventArgs e, string character)
    {
        // With Ctrl, the character can be that of the US key.
        var typed = Printable(e.AlternateKeyText) ?? character;
        var lower = typed.ToLowerInvariant();
        if (Signs(e) is { } signs && (Same(signs.Alone) || Same(signs.Shifted)))
        {
            return signs.Alone.ToLowerInvariant();
        }
        return !e.KeyModifiers.HasFlag(KeyModifiers.Shift) || lower != typed ? lower
            : e.PhysicalKey.ToQwertyKeySymbol(true) == typed ? e.PhysicalKey.ToQwertyKeySymbol()
            : !char.IsAsciiDigit(typed[0]) && e.Key is >= Key.D0 and <= Key.D9 ? $"{e.Key - Key.D0}"
            : null;

        // Caps Lock can have chosen the case.
        bool Same(string? sign) => string.Equals(typed, sign, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns what a key beside the keypad types, when the system tells.</summary>
    private KeySigns? Signs(KeyEventArgs e) =>
        KeyNames.IsOnKeypad(e) ? null
        : layout is null ? KeyboardLayout.Find(e)
        : layout.Find(e);

    private static string? UsKey(KeyEventArgs e, bool shift = false) =>
        Printable(e.PhysicalKey.ToQwertyKeySymbol(shift));

    private static string? Printable(string? text) =>
        string.IsNullOrEmpty(text) || char.IsControl(text[0]) ? null : text;

    /// <summary>
    /// Returns what a key of macOS types without Ctrl and Option. The other values of the event are those with
    /// Option, the name of the key too.
    /// </summary>
    private static string? WithoutOption(KeyEventArgs e, bool control) =>
        control
            ? WithControl(e, Printable(e.AlternateKeyText))
            : Printable(e.AlternateKeyText) ?? UsKey(e, e.KeyModifiers.HasFlag(KeyModifiers.Shift));

    /// <summary>Returns what a key gives a program together with Ctrl or Alt.</summary>
    private static string? Character(KeyEventArgs e, bool control)
    {
        var typed = OnLayout(e);
        if (!control && typed is not null)
        {
            return typed;
        }
        var first = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 'A' : 'a';
        return IsLetter(e, typed) ? $"{(char)(first + (e.Key - Key.A))}" : WithControl(e, typed);
    }

    /// <summary>
    /// Returns the character whose control code a key sends. The codes are those of the ASCII characters, so a key that
    /// types another one takes the US key in its place. The code of a letter can end a line or a program, so only a key
    /// of another script gets it that way.
    /// </summary>
    /// <param name="e">The event.</param>
    /// <param name="typed">What the key types without Ctrl; null when the system does not tell.</param>
    private static string? WithControl(KeyEventArgs e, string? typed)
    {
        if (typed is [>= ' ' and < '\u007f'])
        {
            return typed;
        }
        var place = e.PhysicalKey.ToQwertyKeySymbol(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        return place is [var sign] && char.IsAsciiLetter(sign) && !KeyScript.IsOther(typed)
            ? typed
            : place;
    }

    /// <summary>
    /// Returns what a key types on the user's layout without Ctrl and Alt, or null when the system does not tell. Shift
    /// and, on X11, AltGr count. The symbol alone is not enough: Windows gives none with Ctrl and another one with Alt, and
    /// X11 none for some signs, such as the parentheses.
    /// </summary>
    private static string? OnLayout(KeyEventArgs e) =>
        Printable(e.AlternateKeyText) ?? Printable(e.KeySymbol);
}
