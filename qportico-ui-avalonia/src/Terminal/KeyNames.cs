using Avalonia.Input;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>Names the keys that do not type.</summary>
internal static class KeyNames
{
    private static readonly Dictionary<Key, TerminalKey> _keys = new()
    {
        [Key.Enter] = TerminalKey.Enter,
        [Key.Tab] = TerminalKey.Tab,
        [Key.Back] = TerminalKey.Backspace,
        [Key.Escape] = TerminalKey.Escape,
        [Key.Up] = TerminalKey.Up,
        [Key.Down] = TerminalKey.Down,
        [Key.Left] = TerminalKey.Left,
        [Key.Right] = TerminalKey.Right,
        [Key.Home] = TerminalKey.Home,
        [Key.End] = TerminalKey.End,
        [Key.PageUp] = TerminalKey.PageUp,
        [Key.PageDown] = TerminalKey.PageDown,
        [Key.Insert] = TerminalKey.Insert,
        [Key.Delete] = TerminalKey.Delete,
        [Key.PrintScreen] = TerminalKey.PrintScreen,
        [Key.Pause] = TerminalKey.Pause,
        [Key.Apps] = TerminalKey.Menu,
        [Key.MediaPlayPause] = TerminalKey.PlayPause,
        [Key.MediaStop] = TerminalKey.MediaStop,
        [Key.MediaNextTrack] = TerminalKey.NextTrack,
        [Key.MediaPreviousTrack] = TerminalKey.PreviousTrack,
        [Key.VolumeDown] = TerminalKey.VolumeDown,
        [Key.VolumeUp] = TerminalKey.VolumeUp,
        [Key.VolumeMute] = TerminalKey.Mute,
    };

    private static readonly Dictionary<Key, TerminalKey> _modifiers = new()
    {
        [Key.CapsLock] = TerminalKey.CapsLock,
        [Key.Scroll] = TerminalKey.ScrollLock,
        [Key.NumLock] = TerminalKey.NumLock,
        [Key.LeftShift] = TerminalKey.LeftShift,
        [Key.RightShift] = TerminalKey.RightShift,
        [Key.LeftCtrl] = TerminalKey.LeftControl,
        [Key.RightCtrl] = TerminalKey.RightControl,
        [Key.LeftAlt] = TerminalKey.LeftAlt,
        [Key.RightAlt] = TerminalKey.RightAlt,
        [Key.LWin] = TerminalKey.LeftSuper,
        [Key.RWin] = TerminalKey.RightSuper,
    };

    /// <summary>Returns a key that has a name and is no modifier key, or null.</summary>
    /// <param name="e">The event.</param>
    internal static TerminalKey? Find(KeyEventArgs e) =>
        e.Key switch
        {
            >= Key.F1 and <= Key.F24 => TerminalKey.F1 + (e.Key - Key.F1),
            // 5 without Num Lock.
            Key.Clear when e.PhysicalKey == PhysicalKey.NumPad5 => TerminalKey.KeypadBegin,
            _ => _keys.TryGetValue(e.Key, out var key) ? key : null,
        };

    /// <summary>Returns a modifier or lock key, or null for any other.</summary>
    /// <param name="e">The event.</param>
    internal static TerminalKey? Modifier(KeyEventArgs e) =>
        KeyState.IsAltGrKey(e) ? TerminalKey.AltGr
        : _modifiers.TryGetValue(e.Key, out var key) ? key
        : null;

    /// <summary>Reports whether the key is on the keypad.</summary>
    /// <param name="e">The event.</param>
    internal static bool IsOnKeypad(KeyEventArgs e) =>
        e.PhysicalKey
            is >= PhysicalKey.NumPad0
                and <= PhysicalKey.NumPad9
                or PhysicalKey.NumPadAdd
                or PhysicalKey.NumPadComma
                or PhysicalKey.NumPadDecimal
                or PhysicalKey.NumPadDivide
                or PhysicalKey.NumPadEnter
                or PhysicalKey.NumPadEqual
                or PhysicalKey.NumPadMultiply
                or PhysicalKey.NumPadSubtract;
}
