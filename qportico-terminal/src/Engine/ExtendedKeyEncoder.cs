using System.Globalization;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Encodes keys for <c>modifyOtherKeys</c> of xterm. A plain Enter, Tab and Backspace stay as they are, so
/// that a user can type <c>reset</c> after a program that ended without turning it off.
/// </summary>
internal static class ExtendedKeyEncoder
{
    private const int Tab = 9;
    private const int Enter = 13;
    private const int Escape = 27;
    private const int Backspace = 127;

    /// <summary>Encodes a key that has another form than usual.</summary>
    /// <param name="press">The key, with no other modifiers than Shift, Alt and Ctrl.</param>
    /// <param name="level">The level a program asked for.</param>
    /// <returns>What the key sends, or null when <see cref="KeyEncoder"/> has its form.</returns>
    internal static string? Encode(TerminalKeyPress press, int level) =>
        level switch
        {
            1 => Ambiguous(press),
            2 => Modified(press),
            _ => null,
        };

    /// <summary>Level 1 of <c>modifyOtherKeys</c>: keys that would send what another key sends.</summary>
    private static string? Ambiguous(TerminalKeyPress press)
    {
        var modifiers = press.Modifiers;
        var control = modifiers.HasFlag(TerminalModifiers.Control);
        return press.Key switch
        {
            // Alt alone puts an escape before the key.
            _ when modifiers is TerminalModifiers.None or TerminalModifiers.Alt => null,
            TerminalKey.Enter => Other(Enter, modifiers),
            TerminalKey.Tab when control && !modifiers.HasFlag(TerminalModifiers.Shift) => Other(
                Tab,
                modifiers
            ),
            TerminalKey.Character
                when control
                    && !IsControl(press)
                    && KittyKeyEncoder.Scalar(press.Character) is { } scalar => Other(
                scalar,
                modifiers
            ),
            _ => null,
        };
    }

    /// <summary>Level 2 of <c>modifyOtherKeys</c>: all keys with modifiers that do not type text.</summary>
    private static string? Modified(TerminalKeyPress press)
    {
        var modifiers = press.Modifiers;
        return press.Key switch
        {
            _ when modifiers == TerminalModifiers.None => null,
            TerminalKey.Enter => Other(Enter, modifiers),
            TerminalKey.Tab when modifiers != TerminalModifiers.Shift => Other(Tab, modifiers),
            TerminalKey.Escape => Other(Escape, modifiers),
            TerminalKey.Backspace when modifiers != TerminalModifiers.Control => Other(
                modifiers.HasFlag(TerminalModifiers.Control) ? '\b' : Backspace,
                modifiers
            ),
            TerminalKey.Character
                when !Types(modifiers) && KittyKeyEncoder.Scalar(press.Character) is { } scalar =>
                Other(scalar, modifiers),
            _ => null,
        };
    }

    private static string Other(int code, TerminalModifiers modifiers) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"\e[27;{KeyEncoder.Parameter(modifiers)};{code}~"
        );

    /// <summary>True when a character key types its character.</summary>
    private static bool Types(TerminalModifiers modifiers) =>
        (modifiers & ~TerminalModifiers.Shift) == 0;

    /// <summary>True when the key with Ctrl has a control code of its own. xterm leaves out <c>?</c>.</summary>
    private static bool IsControl(TerminalKeyPress press) =>
        press.Character != "?"
        && KeyEncoder.Control(press.Character ?? "") is [var code]
        && char.IsControl(code);
}
