using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Encodes keys in the kitty keyboard protocol: <c>CSI key : shifted : base ; modifiers : event ; text u</c>.
/// <see cref="ExtendedKeys"/> has the flags a program asked for.
/// </summary>
internal static class KittyKeyEncoder
{
    private const TerminalModifiers _locks = TerminalModifiers.CapsLock | TerminalModifiers.NumLock;

    /// <summary>Encodes a key.</summary>
    /// <param name="press">The key.</param>
    /// <param name="flags">What the program asked for, not 0.</param>
    /// <returns>What it sends, empty for nothing, or null when <see cref="KeyEncoder"/> has its form.</returns>
    internal static string? Encode(TerminalKeyPress press, int flags)
    {
        if (!Has(flags, ExtendedKeys.EventTypes))
        {
            if (press.Action == TerminalKeyAction.Release)
            {
                return "";
            }
            press = press with { Action = TerminalKeyAction.Press };
        }
        var all = Has(flags, ExtendedKeys.AllKeys);
        if (press.Key >= TerminalKey.CapsLock && !all)
        {
            return "";
        }
        var isUsual = !all && !Has(flags, ExtendedKeys.Disambiguate);
        if (isUsual && !Has(flags, ExtendedKeys.EventTypes))
        {
            // The other two flags only add to a code.
            return null;
        }
        press = press with { OnKeypad = press.OnKeypad && !isUsual };
        if (press.Key == TerminalKey.Character)
        {
            // The locks alone do not stop a key from typing.
            var types = !all && (press.Modifiers & ~(TerminalModifiers.Shift | _locks)) == 0;
            isUsual &= !press.Modifiers.HasFlag(TerminalModifiers.Super);
            return (types || isUsual) && press.Action != TerminalKeyAction.Release
                ? null
                : Character(press, flags);
        }
        var isPlain = !all && (press.Modifiers & ~_locks) == 0;
        return press.Key switch
        {
            // So that a user can type a command after a program that ended without turning the form off.
            TerminalKey.Enter
            or TerminalKey.Tab
            or TerminalKey.Backspace when isPlain && !press.OnKeypad => press.Action
            == TerminalKeyAction.Release
                ? ""
                : null,
            TerminalKey.Escape
                when isPlain && isUsual && press.Action != TerminalKeyAction.Release => null,
            _ => Named(press, all),
        };
    }

    /// <summary>Encodes typed text that belongs to no key.</summary>
    /// <param name="text">The text.</param>
    /// <param name="flags">What the program asked for.</param>
    internal static string Text(string text, int flags) =>
        Has(flags, ExtendedKeys.AllKeys) && Has(flags, ExtendedKeys.AssociatedText)
            ? Sequence("0", default(TerminalKeyPress), text, 'u')
            : text;

    private static string? Character(TerminalKeyPress press, int flags)
    {
        var alternates = Has(flags, ExtendedKeys.AlternateKeys);
        var plain = press.Plain ?? press.Character;
        // Without the alternates a program knows Ctrl+C on a Cyrillic layout only by the key's place.
        if (
            !alternates
            && press.Modifiers.HasFlag(TerminalModifiers.Control)
            && plain is [> '\u007f', ..]
            && press.Base is { } usKey
            && (KeyScript.IsOther(plain) || !char.IsAsciiLetter(usKey[0]))
        )
        {
            plain = usKey;
        }
        if (Scalar(plain) is not { } code)
        {
            return press.Action == TerminalKeyAction.Release ? "" : null;
        }
        var text =
            Has(flags, ExtendedKeys.AssociatedText) && Has(flags, ExtendedKeys.AllKeys)
                ? press.Text
                : null;
        if (press.OnKeypad && Keypad(press.Character) is { } keypad)
        {
            return Sequence(Number(keypad), press, text, 'u');
        }
        var key = Number(code);
        if (alternates)
        {
            var shifted =
                press.Modifiers.HasFlag(TerminalModifiers.Shift)
                && Scalar(press.Character) is { } typed
                && typed != code
                    ? Number(typed)
                    : "";
            var place = Scalar(press.Base) is { } us && us != code ? $":{Number(us)}" : "";
            key += (shifted + place).Length == 0 ? "" : $":{shifted}{place}";
        }
        return Sequence(key, press, text, 'u');
    }

    private static string Named(TerminalKeyPress press, bool all)
    {
        if (press.OnKeypad && KeypadNamed(press.Key) is { } keypad)
        {
            return Sequence(Number(keypad), press, null, 'u');
        }
        if (
            !all
            && press.Action != TerminalKeyAction.Release
            && (press.Modifiers & ~(TerminalModifiers.Shift | _locks)) == 0
            && KeypadText(press.Key) is { } typed
        )
        {
            return typed;
        }
        return Letter(press.Key) is { } letter ? Cursor(press, letter)
            : Tilde(press.Key) is { } number ? Sequence(Number(number), press, null, '~')
            : Sequence(Number(Code(press.Key)), press, null, 'u');
    }

    private static string Cursor(TerminalKeyPress press, char letter) =>
        press.Modifiers == 0 && press.Action == TerminalKeyAction.Press
            ? $"\e[{letter}"
            : Sequence("1", press, null, letter);

    private static string Sequence(string key, TerminalKeyPress press, string? text, char final)
    {
        var sequence = new StringBuilder("\e[").Append(key);
        var points = Points(text);
        if (press.Modifiers != 0 || press.Action != TerminalKeyAction.Press)
        {
            sequence.Append(';').Append(Number(KeyEncoder.Parameter(press.Modifiers)));
            if (press.Action != TerminalKeyAction.Press)
            {
                sequence.Append(':').Append(Number(1 + (int)press.Action));
            }
        }
        else if (points.Length > 0)
        {
            sequence.Append(';');
        }
        if (points.Length > 0)
        {
            sequence.Append(';').Append(points);
        }
        return sequence.Append(final).ToString();
    }

    /// <summary>The characters of a text by number. The protocol allows no control character.</summary>
    private static string Points(string? text) =>
        string.Join(
            ':',
            (text ?? "")
                .EnumerateRunes()
                .Where(rune => !Rune.IsControl(rune))
                .Select(rune => Number(rune.Value))
        );

    private static char? Letter(TerminalKey key) =>
        key switch
        {
            TerminalKey.Up => 'A',
            TerminalKey.Down => 'B',
            TerminalKey.Right => 'C',
            TerminalKey.Left => 'D',
            TerminalKey.KeypadBegin => 'E',
            TerminalKey.End => 'F',
            TerminalKey.Home => 'H',
            TerminalKey.F1 => 'P',
            TerminalKey.F2 => 'Q',
            TerminalKey.F4 => 'S',
            _ => null,
        };

    private static int? Tilde(TerminalKey key) =>
        key switch
        {
            TerminalKey.Insert => 2,
            TerminalKey.Delete => 3,
            TerminalKey.PageUp => 5,
            TerminalKey.PageDown => 6,
            // With R it would look like the answer to a query for the cursor's position.
            TerminalKey.F3 => 13,
            TerminalKey.F5 => 15,
            >= TerminalKey.F6 and <= TerminalKey.F10 => 17 + (key - TerminalKey.F6),
            TerminalKey.F11 => 23,
            TerminalKey.F12 => 24,
            _ => null,
        };

    private static int Code(TerminalKey key) =>
        key switch
        {
            TerminalKey.Enter => 13,
            TerminalKey.Tab => 9,
            TerminalKey.Backspace => 127,
            TerminalKey.Escape => 27,
            >= TerminalKey.F13 and <= TerminalKey.F24 => 57376 + (key - TerminalKey.F13),
            TerminalKey.KeypadEnter => 57414,
            TerminalKey.KeypadAdd => 57413,
            TerminalKey.KeypadSubtract => 57412,
            TerminalKey.KeypadMultiply => 57411,
            TerminalKey.KeypadDivide => 57410,
            TerminalKey.CapsLock => 57358,
            TerminalKey.ScrollLock => 57359,
            TerminalKey.NumLock => 57360,
            TerminalKey.PrintScreen => 57361,
            TerminalKey.Pause => 57362,
            TerminalKey.Menu => 57363,
            TerminalKey.PlayPause => 57430,
            TerminalKey.MediaStop => 57432,
            TerminalKey.NextTrack => 57435,
            TerminalKey.PreviousTrack => 57436,
            TerminalKey.VolumeDown => 57438,
            TerminalKey.VolumeUp => 57439,
            TerminalKey.Mute => 57440,
            TerminalKey.LeftShift => 57441,
            TerminalKey.LeftControl => 57442,
            TerminalKey.LeftAlt => 57443,
            TerminalKey.LeftSuper => 57444,
            TerminalKey.RightShift => 57447,
            TerminalKey.RightControl => 57448,
            TerminalKey.RightAlt => 57449,
            TerminalKey.RightSuper => 57450,
            TerminalKey.AltGr => 57453,
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, "No code"),
        };

    private static int? KeypadNamed(TerminalKey key) =>
        key switch
        {
            TerminalKey.Enter => 57414,
            TerminalKey.Left => 57417,
            TerminalKey.Right => 57418,
            TerminalKey.Up => 57419,
            TerminalKey.Down => 57420,
            TerminalKey.PageUp => 57421,
            TerminalKey.PageDown => 57422,
            TerminalKey.Home => 57423,
            TerminalKey.End => 57424,
            TerminalKey.Insert => 57425,
            TerminalKey.Delete => 57426,
            _ => null,
        };

    private static int? Keypad(string? typed) =>
        typed switch
        {
            [>= '0' and <= '9' and var digit] => 57399 + (digit - '0'),
            "." => 57409,
            "/" => 57410,
            "*" => 57411,
            "-" => 57412,
            "+" => 57413,
            "=" => 57415,
            "," => 57416,
            _ => null,
        };

    private static string? KeypadText(TerminalKey key) =>
        key switch
        {
            TerminalKey.KeypadAdd => "+",
            TerminalKey.KeypadSubtract => "-",
            TerminalKey.KeypadMultiply => "*",
            TerminalKey.KeypadDivide => "/",
            _ => null,
        };

    /// <summary>Gives the only character of a text, or null.</summary>
    /// <param name="text">The text.</param>
    internal static int? Scalar(string? text) =>
        !string.IsNullOrEmpty(text)
        && Rune.TryGetRuneAt(text, 0, out var rune)
        && rune.Utf16SequenceLength == text.Length
            ? rune.Value
            : null;

    private static bool Has(int flags, int flag) => (flags & flag) != 0;

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
}
