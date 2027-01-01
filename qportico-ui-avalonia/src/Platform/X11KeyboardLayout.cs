using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Input;

namespace QPortico.Ui.Platform;

/// <summary>
/// Linux: keeps the keys of the X server, with up to four layouts at once. Each key event names the layout in use, so a
/// switch between them needs no query.
/// </summary>
/// <remarks>
/// The server can be slow or stopped, so a background task asks it, over a connection of its own. Until the first
/// answer and once the connection is lost the keys are unknown.
/// </remarks>
/// <param name="server">The name of the display; null for the one of the program.</param>
internal sealed class X11KeyboardLayout(string? server = null) : IKeyboardLayout
{
    private const string _x11 = "libX11.so.6";
    private const int _keys = 256;
    private const int _groups = 4;
    private const int _groupShift = 13;
    private const uint _shift = 1;
    private const uint _coreKeyboard = 0x100;

    /// <summary>Another keyboard, and other keys on the same one.</summary>
    private const nuint _changes = 1 | 2;

    /// <summary>The longest event, 24 numbers of the size of a pointer, and room.</summary>
    private const int _eventBytes = 256;

    private volatile KeySignTable? _table;

    /// <inheritdoc/>
    public KeySigns? Find(KeyEventArgs e) =>
        e.PlatformKeyInfo
            is {
                Format: KnownPlatformKeyInfoFormats.X11,
                ScanCode: { } key and < _keys,
                Modifiers: { } state
            }
            ? _table?[((state >> _groupShift) % _groups * _keys) + key]
            : null;

    /// <summary>Reads the keys, and again after each change, until it is canceled or the server is gone.</summary>
    /// <param name="cancellation">Ends it.</param>
    internal async Task FollowAsync(CancellationToken cancellation)
    {
        try
        {
            while (await ReadAsync(cancellation).ConfigureAwait(false)) { }
        }
        finally
        {
            _table = null;
        }
    }

    /// <summary>
    /// Reads the keys over a new connection, which is asked to tell of changes first, and waits for one. So none is missed.
    /// </summary>
    /// <returns>False when the server is gone or does not tell.</returns>
    private async Task<bool> ReadAsync(CancellationToken cancellation)
    {
        var display = XOpenDisplay(server is null ? null : Encoding.UTF8.GetBytes(server + "\0"));
        if (display == 0)
        {
            return false;
        }
        try
        {
            X11Loss.Watch(display);
            if (
                XkbQueryExtension(display, out _, out _, out _, out _, out _) == 0
                || XkbSelectEvents(display, _coreKeyboard, _changes, _changes) == 0
            )
            {
                return false;
            }
            var table = new KeySignTable(_groups * _keys, (key, shift) =>
                Read(display, key, shift)
            );
            if (X11Loss.IsLost)
            {
                return false;
            }
            _table = table;
            return await WaitAsync(display, cancellation).ConfigureAwait(false);
        }
        finally
        {
            _ = XCloseDisplay(display);
        }
    }

    /// <summary>Waits for an event without holding a thread.</summary>
    private static async Task<bool> WaitAsync(nint display, CancellationToken cancellation)
    {
        // The socket closes its own copy.
        using var copy = new SafeSocketHandle(dup(XConnectionNumber(display)), ownsHandle: true);
        using var socket = new Socket(copy);
        while (XPending(display) == 0)
        {
            if (X11Loss.IsLost)
            {
                return false;
            }
            _ = await socket.ReceiveAsync(Memory<byte>.Empty, cancellation).ConfigureAwait(false);
        }
        var taken = new byte[_eventBytes];
        while (!X11Loss.IsLost && XPending(display) > 0)
        {
            _ = XNextEvent(display, taken);
        }
        return !X11Loss.IsLost;
    }

    private static string? Read(nint display, int key, bool shift)
    {
        var state = ((uint)(key / _keys) << _groupShift) | (shift ? _shift : 0);
        return
            XkbLookupKeySym(display, (byte)(key % _keys), state, out _, out var symbol) != 0
            && symbol != 0
            ? Text(display, symbol)
            : null;
    }

    /// <summary>Returns the character of a symbol of X; null for a dead key and a key that types nothing.</summary>
    private static string? Text(nint display, nuint symbol)
    {
        // The symbols of Latin-1 are its characters, and those from Unicode have a mark.
        if (symbol is (>= 0x20 and <= 0x7e) or (>= 0xa0 and <= 0xff))
        {
            return $"{(char)symbol}";
        }
        if (symbol >> 24 == 1)
        {
            return Rune.TryCreate((int)(symbol & 0xffffff), out var rune) ? $"{rune}" : null;
        }
        // The older symbols of the other alphabets, as text of the locale.
        var bytes = new byte[16];
        var length = XkbTranslateKeySym(display, ref symbol, 0, bytes, bytes.Length, out _);
        var text = Encoding.UTF8.GetString(bytes, 0, Math.Clamp(length, 0, bytes.Length));
        return text.Contains('\ufffd', StringComparison.Ordinal) ? null : text;
    }

    [DllImport("libc")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int dup(int file);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint XOpenDisplay(byte[]? name);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XCloseDisplay(nint display);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XConnectionNumber(nint display);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XPending(nint display);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XNextEvent(nint display, [Out] byte[] taken);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XkbQueryExtension(
        nint display,
        out int opcode,
        out int firstEvent,
        out int firstError,
        out int major,
        out int minor
    );

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XkbSelectEvents(nint display, uint device, nuint bits, nuint values);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XkbLookupKeySym(
        nint display,
        byte key,
        uint state,
        out uint used,
        out nuint symbol
    );

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int XkbTranslateKeySym(
        nint display,
        ref nuint symbol,
        uint state,
        [Out] byte[] text,
        int size,
        out int more
    );
}
