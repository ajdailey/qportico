namespace QPortico.Terminal.Engine;

/// <summary>The modes that are only on or off and that no screen class holds.</summary>
[Flags]
internal enum Mode
{
    None = 0,

    /// <summary>Mode 20: a line feed also returns, and Enter sends both.</summary>
    NewLine = 1 << 0,

    /// <summary>Mode ?1: the cursor keys send SS3.</summary>
    ApplicationCursor = 1 << 1,

    /// <summary>Mode ?5: the default colors are swapped.</summary>
    Reverse = 1 << 2,

    /// <summary>Mode ?12.</summary>
    CursorBlinks = 1 << 3,

    /// <summary>Mode ?25.</summary>
    CursorVisible = 1 << 4,

    /// <summary>Mode ?66: the keypad sends SS3.</summary>
    ApplicationKeypad = 1 << 5,

    /// <summary>Mode ?1004: the program gets the focus.</summary>
    Focus = 1 << 6,

    /// <summary>Mode ?1006: the form of mouse reports.</summary>
    SgrMouse = 1 << 7,

    /// <summary>Mode ?1007: the wheel sends arrow keys on the alternate screen.</summary>
    AlternateScroll = 1 << 8,

    /// <summary>Mode ?2004: pasted text is marked.</summary>
    BracketedPaste = 1 << 9,

    /// <summary>Mode ?2026: a marked update goes on.</summary>
    Updating = 1 << 10,

    /// <summary>Mode ?2031: the program is told when the user's colors become light or dark.</summary>
    SchemeReports = 1 << 11,

    /// <summary>
    /// Mode ?80: a picture starts at the top left of the screen, does not scroll and leaves the cursor.
    /// </summary>
    PictureAtTop = 1 << 12,

    /// <summary>Mode ?8452: the cursor goes behind a picture, not under its first column.</summary>
    CursorAfterPicture = 1 << 13,
}

/// <summary>Which mouse events the program gets. The values are the numbers of the modes.</summary>
internal enum MouseTracking
{
    None = 0,
    Press = 9,
    PressAndRelease = 1000,
    Drag = 1002,
    Any = 1003,
}
