using System.Runtime.InteropServices;
using Avalonia.Input;

namespace QPortico.Ui.Platform;

/// <summary>macOS: asks the layout in use, with an input method the one under it.</summary>
internal sealed class MacKeyboardLayout : IKeyboardLayout
{
    private const string _carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const string _foundation =
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private const int _keys = 128;
    private const ushort _display = 3;
    private const uint _shift = 2;
    private const uint _noDeadKeys = 1;

    private nint _source;
    private byte _kind;
    private KeySignTable? _table;

    /// <inheritdoc/>
    public KeySigns? Find(KeyEventArgs e) =>
        e.PlatformKeyInfo is { Format: KnownPlatformKeyInfoFormats.MacOS, ScanCode: { } key }
            ? Table()?[key]
            : null;

    /// <summary>
    /// Returns the keys of the layout in use. They are read again when the layout or the kind of keyboard is another
    /// one. Null on any thread but the first: the system ends a program that asks from another.
    /// </summary>
    internal KeySignTable? Table()
    {
        if (pthread_main_np() == 0)
        {
            return null;
        }
        var source = TISCopyCurrentKeyboardLayoutInputSource();
        if (source == 0)
        {
            return null;
        }
        var kind = LMGetKbdType();
        if (_source != 0 && kind == _kind && CFEqual(source, _source) != 0)
        {
            CFRelease(source);
            return _table;
        }
        if (_source != 0)
        {
            CFRelease(_source);
        }
        (_source, _kind) = (source, kind);
        // The source owns it and stays until the next one.
        var layout = Layout(source);
        return _table =
            layout == 0
                ? null
                : new KeySignTable(_keys, (key, shift) => Read(key, shift, layout, kind));
    }

    private static nint Layout(nint source)
    {
        var name = Marshal.ReadIntPtr(
            NativeLibrary.GetExport(NativeLibrary.Load(_carbon), "kTISPropertyUnicodeKeyLayoutData")
        );
        var data = TISGetInputSourceProperty(source, name);
        return data == 0 || CFDataGetLength(data) <= 0 ? 0 : CFDataGetBytePtr(data);
    }

    private static string? Read(int key, bool shift, nint layout, byte kind)
    {
        uint waiting = 0;
        var text = new char[8];
        var failure = UCKeyTranslate(
            layout,
            (ushort)key,
            _display,
            shift ? _shift : 0,
            kind,
            _noDeadKeys,
            ref waiting,
            (nuint)text.Length,
            out var length,
            text
        );
        return failure != 0 || length > (nuint)text.Length
            ? null
            : new string(text, 0, (int)length);
    }

    [DllImport("libc")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int pthread_main_np();

    [DllImport(_carbon)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint TISCopyCurrentKeyboardLayoutInputSource();

    [DllImport(_carbon)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint TISGetInputSourceProperty(nint source, nint name);

    [DllImport(_carbon)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern byte LMGetKbdType();

    [DllImport(_carbon, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int UCKeyTranslate(
        nint layout,
        ushort key,
        ushort action,
        uint modifiers,
        uint kind,
        uint options,
        ref uint waiting,
        nuint size,
        out nuint length,
        [Out] char[] text
    );

    [DllImport(_foundation)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern byte CFEqual(nint one, nint other);

    [DllImport(_foundation)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void CFRelease(nint held);

    [DllImport(_foundation)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CFDataGetLength(nint data);

    [DllImport(_foundation)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CFDataGetBytePtr(nint data);
}
