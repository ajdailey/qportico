using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace QPortico.Core.Util.Os;

/// <summary>Who is at the other end of a local socket, on Linux and macOS.</summary>
internal static class UnixPeer
{
    private const int _socketLevel = 1; // SOL_SOCKET
    private const int _peerCredentials = 17; // SO_PEERCRED

    /// <summary>Returns the user number the program acts as.</summary>
    [DllImport("libc", EntryPoint = "geteuid")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern uint Account();

    /// <summary>Returns the user number of the program at the other end.</summary>
    /// <exception cref="SocketException">The system does not say.</exception>
    internal static uint OnLinux(Socket socket)
    {
        // struct ucred: the process, the user and the group.
        var peer = new byte[3 * sizeof(uint)];
        return socket.GetRawSocketOption(_socketLevel, _peerCredentials, peer) == peer.Length
            ? BitConverter.ToUInt32(peer, sizeof(uint))
            : throw new SocketException((int)SocketError.OperationNotSupported);
    }

    /// <inheritdoc cref="OnLinux"/>
    internal static uint OnMac(Socket socket) =>
        GetPeer(socket.SafeHandle, out var user, out _) == 0
            ? user
            : throw new SocketException(Marshal.GetLastPInvokeError());

    [DllImport("libc", EntryPoint = "getpeereid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int GetPeer(SafeSocketHandle socket, out uint user, out uint group);
}
