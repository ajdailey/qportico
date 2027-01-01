using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>Encodes keys and pasted text as xterm does.</summary>
internal static class KeyEncoder
{
    /// <summary>The arrow keys one wheel step sends on the alternate screen.</summary>
    internal const int ArrowsPerWheelStep = 3;

    /// <summary>The modifiers that have a usual form.</summary>
    internal const TerminalModifiers Usual =
        TerminalModifiers.Shift | TerminalModifiers.Alt | TerminalModifiers.Control;

    /// <summary>Encodes a key.</summary>
    /// <param name="press">The key.</param>
    /// <param name="applicationCursor">True when the program asked for application cursor keys.</param>
    /// <param name="applicationKeypad">True when the program asked for application keypad keys.</param>
    /// <param name="newLine">True when Enter also sends a line feed.</param>
    /// <returns>What the key sends; empty when it sends nothing.</returns>
    internal static string Encode(
        TerminalKeyPress press,
        bool applicationCursor,
        bool applicationKeypad,
        bool newLine = false
    )
    {
        if (press.Action == TerminalKeyAction.Release)
        {
            return "";
        }
        if (press.Text is { } typed)
        {
            return typed;
        }
        if (press.Modifiers.HasFlag(TerminalModifiers.Super))
        {
            return "";
        }
        var modifiers = press.Modifiers & Usual;
        var cursor = applicationCursor && modifiers == TerminalModifiers.None ? "\eO" : "\e[";
        var enter = newLine ? "\r\n" : "\r";
        return press.Key switch
        {
            TerminalKey.Character => Meta(
                modifiers.HasFlag(TerminalModifiers.Control)
                    ? Control(press.Character ?? "")
                    : press.Character ?? "",
                modifiers
            ),
            TerminalKey.Enter => Meta(enter, modifiers),
            TerminalKey.Tab => modifiers.HasFlag(TerminalModifiers.Shift)
                ? "\e[Z"
                : Meta("\t", modifiers),
            TerminalKey.Backspace => Meta(
                modifiers.HasFlag(TerminalModifiers.Control) ? "\b" : "\u007F",
                modifiers
            ),
            TerminalKey.Escape => Meta("\e", modifiers),
            TerminalKey.Up => Letter(cursor, 'A', modifiers),
            TerminalKey.Down => Letter(cursor, 'B', modifiers),
            TerminalKey.Right => Letter(cursor, 'C', modifiers),
            TerminalKey.Left => Letter(cursor, 'D', modifiers),
            TerminalKey.Home => Letter(cursor, 'H', modifiers),
            TerminalKey.End => Letter(cursor, 'F', modifiers),
            TerminalKey.Insert => Number(2, modifiers),
            TerminalKey.Delete => Number(3, modifiers),
            TerminalKey.PageUp => Number(5, modifiers),
            TerminalKey.PageDown => Number(6, modifiers),
            TerminalKey.F1 => Letter("\eO", 'P', modifiers),
            TerminalKey.F2 => Letter("\eO", 'Q', modifiers),
            TerminalKey.F3 => Letter("\eO", 'R', modifiers),
            TerminalKey.F4 => Letter("\eO", 'S', modifiers),
            TerminalKey.F5 => Number(15, modifiers),
            TerminalKey.F6 => Number(17, modifiers),
            TerminalKey.F7 => Number(18, modifiers),
            TerminalKey.F8 => Number(19, modifiers),
            TerminalKey.F9 => Number(20, modifiers),
            TerminalKey.F10 => Number(21, modifiers),
            TerminalKey.F11 => Number(23, modifiers),
            TerminalKey.F12 => Number(24, modifiers),
            TerminalKey.KeypadEnter => Keypad(enter, 'M'),
            TerminalKey.KeypadAdd => Keypad("+", 'k'),
            TerminalKey.KeypadSubtract => Keypad("-", 'm'),
            TerminalKey.KeypadMultiply => Keypad("*", 'j'),
            TerminalKey.KeypadDivide => Keypad("/", 'o'),
            TerminalKey.KeypadBegin => Letter(cursor, 'E', modifiers),
            _ => "",
        };

        string Keypad(string plain, char letter) =>
            !applicationKeypad ? Meta(plain, modifiers)
            : modifiers == TerminalModifiers.None ? $"\eO{letter}"
            : $"\eO{Parameter(modifiers)}{letter}";
    }

    /// <summary>Encodes a wheel step as arrow keys.</summary>
    /// <param name="action">The direction.</param>
    /// <param name="applicationCursor">True when the program asked for application cursor keys.</param>
    internal static string WheelArrows(MouseAction action, bool applicationCursor)
    {
        var key = action == MouseAction.WheelUp ? TerminalKey.Up : TerminalKey.Down;
        var arrow = Encode(new TerminalKeyPress(key), applicationCursor, applicationKeypad: false);
        return string.Concat(Enumerable.Repeat(arrow, ArrowsPerWheelStep));
    }

    /// <summary>
    /// Encodes pasted text. Without control characters it cannot end the mark for pasted text early
    /// or press a key.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="marked">True when the program asked for the mark.</param>
    /// <returns>What to send; empty when nothing is left.</returns>
    internal static string Paste(string text, bool marked)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var character in text.Replace("\r\n", "\r", StringComparison.Ordinal))
        {
            if (character == '\n')
            {
                clean.Append('\r');
            }
            else if (!char.IsControl(character) || character is '\r' or '\t')
            {
                clean.Append(character);
            }
        }
        return clean.Length == 0 ? ""
            : marked ? $"\e[200~{clean}\e[201~"
            : clean.ToString();
    }

    /// <summary>Gives what a character key sends with Ctrl.</summary>
    /// <param name="text">What the key types.</param>
    /// <returns>A control code, or the text when it has none.</returns>
    internal static string Control(string text) =>
        text.Length != 1
            ? text
            : text[0] switch
            {
                >= 'a' and <= 'z' or >= 'A' and <= 'Z' => $"{(char)(text[0] & 0x1F)}",
                ' ' or '@' or '`' or '2' => "\0",
                '[' or '3' => "\e",
                '\\' or '4' => "\u001C",
                ']' or '5' => "\u001D",
                '^' or '~' or '6' => "\u001E",
                '_' or '/' or '7' => "\u001F",
                '?' or '8' => "\u007F",
                _ => text,
            };

    private static string Meta(string text, TerminalModifiers modifiers) =>
        text.Length > 0 && modifiers.HasFlag(TerminalModifiers.Alt) ? $"\e{text}" : text;

    private static string Letter(string prefix, char letter, TerminalModifiers modifiers) =>
        modifiers == TerminalModifiers.None
            ? $"{prefix}{letter}"
            : $"\e[1;{Parameter(modifiers)}{letter}";

    private static string Number(int number, TerminalModifiers modifiers) =>
        modifiers == TerminalModifiers.None
            ? $"\e[{number}~"
            : $"\e[{number};{Parameter(modifiers)}~";

    /// <summary>1 more than the flags, whose values are xterm's.</summary>
    /// <param name="modifiers">The modifiers.</param>
    internal static int Parameter(TerminalModifiers modifiers) => 1 + (int)modifiers;
}
