using System.Runtime.InteropServices;
using Avalonia.Input;

namespace QPortico.Ui.Platform;

/// <summary>Windows: asks the layout of the calling thread. Each window of the program is on the UI thread.</summary>
internal sealed class WindowsKeyboardLayout : IKeyboardLayout
{
    private const int _keys = 256;
    private const int _shift = 0x10;
    private const int _leftShift = 0xa0;
    private const int _space = 0x20;
    private const byte _down = 0x80;

    /// <summary>Leaves a dead key that waits for its letter as it is.</summary>
    private const uint _keepState = 4;

    private nint _layout;
    private KeySignTable? _table;

    /// <inheritdoc/>
    public KeySigns? Find(KeyEventArgs e) =>
        e.PlatformKeyInfo is { Format: KnownPlatformKeyInfoFormats.Win32, VirtualKey: { } key }
            ? Table()?[key]
            : null;

    /// <summary>
    /// Returns the keys of the layout in use. They are read again when the thread has another one. Null while a dead
    /// key waits and they are not read yet: each key would have the accent.
    /// </summary>
    internal KeySignTable? Table()
    {
        var layout = GetKeyboardLayout(0);
        if (_table is not null && layout == _layout)
        {
            return _table;
        }
        if (Read(_space, false, layout) != " ")
        {
            return null;
        }
        _layout = layout;
        return _table = new KeySignTable(_keys, (key, shift) => Read(key, shift, layout));
    }

    private static string? Read(int key, bool shift, nint layout)
    {
        var scan = MapVirtualKeyEx((uint)key, 0, layout);
        if (scan == 0)
        {
            return null;
        }
        var held = new byte[_keys];
        held[key] = _down;
        if (shift)
        {
            held[_shift] = held[_leftShift] = _down;
        }
        var text = new char[8];
        // Below 0 for a dead key, whose accent is the text.
        var length = Math.Abs(
            ToUnicodeEx((uint)key, scan, held, text, text.Length, _keepState, layout)
        );
        return new string(text, 0, Math.Min(length, text.Length));
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetKeyboardLayout(uint thread);

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint MapVirtualKeyEx(uint key, uint kind, nint layout);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int ToUnicodeEx(
        uint key,
        uint scan,
        byte[] held,
        [Out] char[] text,
        int size,
        uint flags,
        nint layout
    );
}
