namespace QPortico.Core.Terminal;

/// <summary>A key that went down, repeats or went up in a terminal.</summary>
/// <param name="Key">The key; <see cref="TerminalKey.Character"/> for one that types.</param>
/// <param name="Modifiers">The modifier keys held. Those that chose the character are left out, such as AltGr.</param>
/// <param name="Character">
/// For <see cref="TerminalKey.Character"/>, what the key types without Ctrl and Alt; else null.
/// </param>
/// <param name="Plain">
/// For <see cref="TerminalKey.Character"/>, what the key types without any modifier, or null where that is
/// not known.
/// </param>
public readonly record struct TerminalKeyPress(
    TerminalKey Key,
    TerminalModifiers Modifiers = TerminalModifiers.None,
    string? Character = null,
    string? Plain = null
)
{
    /// <summary>What happened to the key.</summary>
    public TerminalKeyAction Action { get; init; }

    /// <summary>The text the key typed, or null when it typed none.</summary>
    public string? Text { get; init; }

    /// <summary>What the key in this place types on a US keyboard, or null where it types nothing.</summary>
    public string? Base { get; init; }

    /// <summary>
    /// True for a key of the keypad. A program sees that only in the kitty keyboard protocol. The keys named after
    /// the keypad depend on Num Lock and on the mode of the keypad instead.
    /// </summary>
    public bool OnKeypad { get; init; }

    /// <summary>Names the key without what it types, which can be part of a password.</summary>
    public override string ToString() => $"{Action} {Key} {Modifiers}";
}

/// <summary>What happened to a key.</summary>
public enum TerminalKeyAction
{
    /// <summary>It went down.</summary>
    Press,

    /// <summary>It is still down, and the system repeats it.</summary>
    Repeat,

    /// <summary>It went up.</summary>
    Release,
}

/// <summary>Modifier keys.</summary>
[Flags]
public enum TerminalModifiers
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>Shift.</summary>
    Shift = 1,

    /// <summary>Alt, or Option on macOS.</summary>
    Alt = 2,

    /// <summary>Ctrl.</summary>
    Control = 4,

    /// <summary>The Windows or Cmd key.</summary>
    Super = 8,

    /// <summary>Caps Lock is on.</summary>
    CapsLock = 64,

    /// <summary>Num Lock is on.</summary>
    NumLock = 128,
}
