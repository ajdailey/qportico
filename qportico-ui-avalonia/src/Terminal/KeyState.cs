using Avalonia.Input;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>Reads the modifier keys held and the locks, which the toolkit gives only in the system's own form.</summary>
internal static class KeyState
{
    private const ulong _x11CapsLock = 0x2;

    // The modifier that Num Lock has on every common X server.
    private const ulong _x11NumLock = 0x10;
    private const uint _x11AltGrKey = 0xfe03;
    private const ulong _windowsNumLock = 0x20;
    private const ulong _windowsCapsLock = 0x80;
    private const ulong _macCapsLock = 0x10000;
    private const ulong _macLeftOption = 0x20;
    private const ulong _macRightOption = 0x40;

    /// <summary>Returns the modifiers a program can learn, the locks included.</summary>
    /// <param name="e">The event.</param>
    internal static TerminalModifiers Held(KeyEventArgs e) =>
        KeyMapper.Modifiers(e.KeyModifiers)
        | (e.KeyModifiers.HasFlag(KeyModifiers.Meta) ? TerminalModifiers.Super : 0)
        | Locks(e);

    /// <summary>Reports whether the key is AltGr. Windows and macOS have only a right Alt key.</summary>
    /// <param name="e">The event.</param>
    internal static bool IsAltGrKey(KeyEventArgs e) =>
        IsX11(e) && e.PlatformKeyInfo?.VirtualKey == _x11AltGrKey;

    /// <summary>
    /// Reports whether Option is held on macOS and not the right one alone. Keys that a program makes can leave out
    /// the side, and then count as left.
    /// </summary>
    /// <param name="e">The event.</param>
    internal static bool IsLeftOption(KeyEventArgs e)
    {
        var state = e.PlatformKeyInfo?.Modifiers;
        return e.KeyModifiers.HasFlag(KeyModifiers.Alt)
            && (Has(state, _macLeftOption) || !Has(state, _macRightOption));
    }

    /// <summary>Reports whether Windows sent the key.</summary>
    /// <param name="e">The event.</param>
    internal static bool IsWindows(KeyEventArgs e) =>
        e.PlatformKeyInfo?.Format == KnownPlatformKeyInfoFormats.Win32;

    private static TerminalModifiers Locks(KeyEventArgs e)
    {
        var state = e.PlatformKeyInfo?.Modifiers;
        var (caps, num) = e.PlatformKeyInfo?.Format switch
        {
            _ when IsX11(e) => (_x11CapsLock, _x11NumLock),
            KnownPlatformKeyInfoFormats.Win32 => (_windowsCapsLock, _windowsNumLock),
            KnownPlatformKeyInfoFormats.MacOS => (_macCapsLock, 0ul),
            _ => default,
        };
        return (Has(state, caps) ? TerminalModifiers.CapsLock : 0)
            | (Has(state, num) ? TerminalModifiers.NumLock : 0);
    }

    /// <summary>Wayland has the same symbols and, with the usual keymaps, the same bits.</summary>
    private static bool IsX11(KeyEventArgs e) =>
        e.PlatformKeyInfo?.Format
            is KnownPlatformKeyInfoFormats.X11
                or KnownPlatformKeyInfoFormats.Wayland;

    private static bool Has(ulong? state, ulong flag) => state is { } held && (held & flag) != 0;
}
