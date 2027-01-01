using System.Runtime.InteropServices;

namespace QPortico.Core.Util.Os;

/// <summary>
/// macOS: settings of the system that a program can choose for itself. A value counts only in this process and is not
/// saved. One that the user has set goes before it.
/// </summary>
internal static class MacDefaults
{
    /// <summary>
    /// Whether a held key offers accents instead of repeating. The system reads it when the first key is typed.
    /// </summary>
    internal const string HeldKeyOffersAccents = "ApplePressAndHoldEnabled";

    private const string _objects = "/usr/lib/libobjc.A.dylib";
    private const string _foundation = "/System/Library/Frameworks/Foundation.framework/Foundation";

    /// <summary>Chooses a value for this process.</summary>
    /// <param name="name">The name of the setting.</param>
    /// <param name="value">The value.</param>
    internal static void Choose(string name, bool value) =>
        WithDefaults(defaults =>
            Send(
                defaults,
                Selector("registerDefaults:"),
                Send(
                    Class("NSDictionary"),
                    Selector("dictionaryWithObject:forKey:"),
                    Send(Class("NSNumber"), Selector("numberWithInt:"), value ? 1 : 0),
                    Text(name)
                )
            )
        );

    /// <summary>Returns the value that counts, or null when there is none.</summary>
    /// <param name="name">The name of the setting.</param>
    internal static bool? Read(string name)
    {
        var value = WithDefaults(defaults =>
            Send(defaults, Selector("objectForKey:"), Text(name)) is 0
                ? -1
                : Send(defaults, Selector("integerForKey:"), Text(name))
        );
        return value < 0 ? null : value != 0;
    }

    private static nint WithDefaults(Func<nint, nint> use)
    {
        // The classes exist once their library is there.
        _ = NativeLibrary.Load(_foundation);
        var pool = OpenPool();
        try
        {
            return use(Send(Class("NSUserDefaults"), Selector("standardUserDefaults")));
        }
        finally
        {
            ClosePool(pool);
        }
    }

    private static nint Text(string text) =>
        Send(Class("NSString"), Selector("stringWithUTF8String:"), UnixCalls.Name(text));

    private static nint Class(string name) => FindClass(UnixCalls.Name(name));

    private static nint Selector(string name) => FindSelector(UnixCalls.Name(name));

    [DllImport(_objects, EntryPoint = "objc_getClass")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint FindClass(byte[] name);

    [DllImport(_objects, EntryPoint = "sel_registerName")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint FindSelector(byte[] name);

    [DllImport(_objects, EntryPoint = "objc_autoreleasePoolPush")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint OpenPool();

    [DllImport(_objects, EntryPoint = "objc_autoreleasePoolPop")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void ClosePool(nint pool);

    [DllImport(_objects, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Send(nint target, nint selector);

    [DllImport(_objects, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Send(nint target, nint selector, nint value);

    [DllImport(_objects, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Send(nint target, nint selector, int value);

    [DllImport(_objects, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Send(nint target, nint selector, byte[] text);

    [DllImport(_objects, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Send(nint target, nint selector, nint first, nint second);
}
