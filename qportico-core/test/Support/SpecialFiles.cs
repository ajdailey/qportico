using System.Net.Sockets;

namespace QPortico.Testing;

/// <summary>Files on Linux and macOS that are no regular ones.</summary>
internal static class SpecialFiles
{
    internal static void SkipOnWindows() =>
        Assert.SkipWhen(Path.DirectorySeparatorChar == '\\', "Windows has no such file");

    /// <summary>The null device of the running system.</summary>
    internal static string NullDevice => Path.DirectorySeparatorChar == '\\' ? "NUL" : "/dev/null";

    /// <summary>Makes a named pipe that nobody writes to.</summary>
    internal static Task MakePipeAsync(string path) => ChildTest.OutputAsync("mkfifo", [path]);

    /// <summary>Makes a socket; the caller disposes it.</summary>
    internal static Socket MakeSocket(string path)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(path));
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
