namespace QPortico.Core.Util.Os;

/// <summary>Who knows what the keys of the keyboard type.</summary>
public enum KeyboardSource
{
    /// <summary>The X server, also the one inside a Wayland desktop.</summary>
    XServer,

    /// <summary>The keyboard layouts of Windows.</summary>
    Windows,

    /// <summary>The keyboard layouts of macOS.</summary>
    Mac,
}
