using System.Runtime.InteropServices;
using System.Text;

namespace QPortico.Core.Util.Os;

/// <summary>
/// Ends this process before Windows Error Reporting looks at it. Its report holds the stacks of all threads, in a
/// folder that every account of the computer can read.
/// </summary>
internal static class WindowsEnd
{
    /// <summary>The exit code of a program that .NET ends after an error, COR_E_FAILFAST.</summary>
    internal const int Code = unchecked((int)0x80131623);

    private const int _standardError = -12;
    private const uint _noWait = 1;
    private const uint _wait = 0;

    /// <summary>A pipe takes a part only as far as it has room.</summary>
    private const int _part = 512;

    /// <summary>
    /// Writes a text to standard error and ends the process. No other thread, handler or finalizer runs, and nothing
    /// waits for the reader of a pipe: a text that does not fit is cut.
    /// </summary>
    /// <param name="text">The text.</param>
    internal static void Now(string text)
    {
        try
        {
            Write(text);
        }
        catch (Exception)
        {
            // For example without memory. The end matters more.
        }
        TerminateProcess(GetCurrentProcess(), Code);
    }

    /// <summary>Not through <see cref="Console"/>: another thread can hold its lock.</summary>
    private static void Write(string text)
    {
        var handle = GetStdHandle(_standardError);
        if (handle is 0 or -1)
        {
            return;
        }
        // Refused for a file and a console, which do not wait for a reader.
        var mode = _noWait;
        var isPipe = SetNamedPipeHandleState(handle, ref mode, 0, 0);
        SendParts(Encoding.UTF8.GetBytes(text), part =>
            WriteFile(handle, part, part.Length, out var written, 0) ? written : 0
        );
        if (isPipe)
        {
            // Other programs can write to the same pipe.
            mode = _wait;
            SetNamedPipeHandleState(handle, ref mode, 0, 0);
        }
    }

    /// <summary>Sends a text in parts until one is not taken whole.</summary>
    /// <param name="text">The text.</param>
    /// <param name="send">Returns how much of a part was taken.</param>
    internal static void SendParts(byte[] text, Func<byte[], int> send)
    {
        foreach (var part in text.Chunk(_part))
        {
            if (send(part) < part.Length)
            {
                return;
            }
        }
    }

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetStdHandle(int which);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetNamedPipeHandleState(
        nint pipe,
        ref uint mode,
        nint mostBytes,
        nint mostTime
    );

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(
        nint file,
        byte[] bytes,
        int count,
        out int written,
        nint overlapped
    );

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(nint process, int code);
}
