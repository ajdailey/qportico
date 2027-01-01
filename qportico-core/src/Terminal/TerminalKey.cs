namespace QPortico.Core.Terminal;

/// <summary>The keys a terminal tells apart.</summary>
public enum TerminalKey
{
    /// <summary>A key that types a character.</summary>
    Character,

    /// <summary>Enter.</summary>
    Enter,

    /// <summary>Tab.</summary>
    Tab,

    /// <summary>Backspace.</summary>
    Backspace,

    /// <summary>Escape.</summary>
    Escape,

    /// <summary>Up arrow.</summary>
    Up,

    /// <summary>Down arrow.</summary>
    Down,

    /// <summary>Left arrow.</summary>
    Left,

    /// <summary>Right arrow.</summary>
    Right,

    /// <summary>Home.</summary>
    Home,

    /// <summary>End.</summary>
    End,

    /// <summary>Page Up.</summary>
    PageUp,

    /// <summary>Page Down.</summary>
    PageDown,

    /// <summary>Insert.</summary>
    Insert,

    /// <summary>Delete.</summary>
    Delete,

    /// <summary>F1.</summary>
    F1,

    /// <summary>F2.</summary>
    F2,

    /// <summary>F3.</summary>
    F3,

    /// <summary>F4.</summary>
    F4,

    /// <summary>F5.</summary>
    F5,

    /// <summary>F6.</summary>
    F6,

    /// <summary>F7.</summary>
    F7,

    /// <summary>F8.</summary>
    F8,

    /// <summary>F9.</summary>
    F9,

    /// <summary>F10.</summary>
    F10,

    /// <summary>F11.</summary>
    F11,

    /// <summary>F12.</summary>
    F12,

    /// <summary>F13.</summary>
    F13,

    /// <summary>F14.</summary>
    F14,

    /// <summary>F15.</summary>
    F15,

    /// <summary>F16.</summary>
    F16,

    /// <summary>F17.</summary>
    F17,

    /// <summary>F18.</summary>
    F18,

    /// <summary>F19.</summary>
    F19,

    /// <summary>F20.</summary>
    F20,

    /// <summary>F21.</summary>
    F21,

    /// <summary>F22.</summary>
    F22,

    /// <summary>F23.</summary>
    F23,

    /// <summary>F24.</summary>
    F24,

    /// <summary>Enter on the keypad, without Num Lock.</summary>
    KeypadEnter,

    /// <summary>Plus on the keypad, without Num Lock.</summary>
    KeypadAdd,

    /// <summary>Minus on the keypad, without Num Lock.</summary>
    KeypadSubtract,

    /// <summary>Multiply on the keypad, without Num Lock.</summary>
    KeypadMultiply,

    /// <summary>Divide on the keypad, without Num Lock.</summary>
    KeypadDivide,

    /// <summary>5 on the keypad, without Num Lock.</summary>
    KeypadBegin,

    /// <summary>Print Screen.</summary>
    PrintScreen,

    /// <summary>Pause.</summary>
    Pause,

    /// <summary>The key that opens a context menu.</summary>
    Menu,

    /// <summary>Play or pause.</summary>
    PlayPause,

    /// <summary>Stop.</summary>
    MediaStop,

    /// <summary>Next track.</summary>
    NextTrack,

    /// <summary>Previous track.</summary>
    PreviousTrack,

    /// <summary>Volume down.</summary>
    VolumeDown,

    /// <summary>Volume up.</summary>
    VolumeUp,

    /// <summary>Mute.</summary>
    Mute,

    /// <summary>Caps Lock. The keys from here on change what others mean.</summary>
    CapsLock,

    /// <summary>Scroll Lock.</summary>
    ScrollLock,

    /// <summary>Num Lock.</summary>
    NumLock,

    /// <summary>The left Shift key.</summary>
    LeftShift,

    /// <summary>The left Ctrl key.</summary>
    LeftControl,

    /// <summary>The left Alt or Option key.</summary>
    LeftAlt,

    /// <summary>The left Windows or Cmd key.</summary>
    LeftSuper,

    /// <summary>The right Shift key.</summary>
    RightShift,

    /// <summary>The right Ctrl key.</summary>
    RightControl,

    /// <summary>The right Alt or Option key.</summary>
    RightAlt,

    /// <summary>The right Windows or Cmd key.</summary>
    RightSuper,

    /// <summary>AltGr, where the system tells it from the right Alt key.</summary>
    AltGr,
}
