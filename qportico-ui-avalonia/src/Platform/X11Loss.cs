using System.Runtime.InteropServices;

namespace QPortico.Ui.Platform;

/// <summary>
/// Keeps the loss of a connection to the X server from ending the program on a background thread. The library ends it
/// by default, and the connection of the toolkit still does so, on its own thread.
/// </summary>
internal static class X11Loss
{
    private const string _x11 = "libX11.so.6";

    private static readonly Lock _lock = new();

    // The library keeps their addresses.
    private static readonly Handler _handler = Take;
    private static readonly ExitHandler _exitHandler = (_, _) => { };

    private static nint _watched;
    private static Handler? _others;
    private static volatile bool _isLost;

    private delegate int Handler(nint display);

    private delegate void ExitHandler(nint display, nint data);

    /// <summary>Whether the connection watched last is lost. Nothing more can be asked over it.</summary>
    internal static bool IsLost => _isLost;

    /// <summary>Watches a connection, in place of the one before.</summary>
    /// <param name="display">The connection.</param>
    internal static void Watch(nint display)
    {
        lock (_lock)
        {
            _isLost = false;
            Volatile.Write(ref _watched, display);
            _others ??= Marshal.GetDelegateForFunctionPointer<Handler>(
                XSetIOErrorHandler(_handler)
            );
        }
        try
        {
            XSetIOErrorExitHandler(display, _exitHandler, 0);
        }
        catch (EntryPointNotFoundException)
        {
            // Before libX11 1.7 a handler cannot keep the program.
        }
    }

    private static int Take(nint display)
    {
        if (display != Volatile.Read(ref _watched))
        {
            return _others?.Invoke(display) ?? 0;
        }
        _isLost = true;
        return 0;
    }

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint XSetIOErrorHandler(Handler handler);

    [DllImport(_x11)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern void XSetIOErrorExitHandler(nint display, ExitHandler handler, nint data);
}
