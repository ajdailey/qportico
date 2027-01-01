namespace QPortico.Core.Terminal;

/// <summary>A mouse event over a terminal.</summary>
/// <param name="Action">What happened.</param>
/// <param name="Button">The button; the one held during a move, or none.</param>
/// <param name="Column">The column.</param>
/// <param name="Row">The visible row.</param>
/// <param name="Modifiers">The modifier keys held.</param>
public readonly record struct TerminalMouse(
    MouseAction Action,
    MouseButton Button,
    int Column,
    int Row,
    TerminalModifiers Modifiers = TerminalModifiers.None
);

/// <summary>What the mouse did.</summary>
public enum MouseAction
{
    /// <summary>A button went down.</summary>
    Press,

    /// <summary>A button went up.</summary>
    Release,

    /// <summary>The pointer moved to another cell.</summary>
    Move,

    /// <summary>One wheel step away from the user.</summary>
    WheelUp,

    /// <summary>One wheel step toward the user.</summary>
    WheelDown,
}

/// <summary>A mouse button.</summary>
public enum MouseButton
{
    /// <summary>None.</summary>
    None,

    /// <summary>The left button.</summary>
    Left,

    /// <summary>The middle button.</summary>
    Middle,

    /// <summary>The right button.</summary>
    Right,
}

/// <summary>What a selection grows by.</summary>
public enum SelectionUnit
{
    /// <summary>A character.</summary>
    Character,

    /// <summary>A word.</summary>
    Word,

    /// <summary>A line.</summary>
    Line,

    /// <summary>
    /// A character, but the selection is the rectangle between the two positions. Each of its rows
    /// is a line of the selected text.
    /// </summary>
    Rectangle,
}
