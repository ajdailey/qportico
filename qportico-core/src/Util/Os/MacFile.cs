using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QPortico.Core.Util.Os;

/// <summary>The calls of macOS.</summary>
internal sealed class MacFile : UnixFile
{
    // O_CLOEXEC, O_NONBLOCK, O_NOCTTY.
    private protected override int OpenFlags => 0x1000000 | 0x4 | 0x20000;

    // O_EVTONLY.
    private protected override int NameOnly => 0x8000;

    /// <summary>
    /// By <c>fstat</c>, on both processors: the device is at 0, the mode is a number of 16 bits at 4, the owner
    /// is at 16, the group at 20, and the own number of a device at 24.
    /// </summary>
    private protected override UnixStatus? StatusOf(int number)
    {
        var status = new byte[256];
        // On x86_64 the plain name has the old structure.
        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? StatusOnIntel(number, status)
                : StatusOnArm(number, status);
        return result < 0
            ? null
            : new UnixStatus(
                BitConverter.ToUInt16(status, 4),
                BitConverter.ToUInt32(status, 24) == 0x03000002,
                BitConverter.ToUInt32(status, 16),
                BitConverter.ToUInt32(status, 20),
                BitConverter.ToInt32(status, 0)
            );
    }

    /// <summary>Removes the access list of a file or folder that was just created.</summary>
    internal void RemoveList(string path)
    {
        using var handle = OpenHandle(path);
        RemoveList(handle);
    }

    /// <summary>Sets an access list without entries, which gives and denies nothing.</summary>
    /// <param name="handle">The open file or folder.</param>
    internal static void RemoveList(SafeFileHandle handle)
    {
        var list = CreateList(0);
        if (list == 0)
        {
            throw UnixCalls.Failure();
        }
        try
        {
            if (
                SetList(UnixCalls.Number(handle), list) < 0
                && Marshal.GetLastPInvokeError() is not UnixCalls.MacNoSupport
            )
            {
                throw UnixCalls.Failure();
            }
        }
        finally
        {
            _ = Free(list);
        }
    }

    /// <summary>
    /// What the system says about a name, a link itself included, which opens nothing. The structure is the
    /// one of <see cref="StatusOf"/>.
    /// </summary>
    /// <returns>Null when nothing has the name.</returns>
    /// <exception cref="IOException">The system does not tell.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not look into the folder.</exception>
    internal static byte[]? StatusOfName(string path)
    {
        var (name, status) = (UnixCalls.Name(path), new byte[256]);
        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? StatusOfNameOnIntel(name, status)
                : StatusOfNameOnArm(name, status);
        return result == 0 ? status
            : Marshal.GetLastPInvokeError() is UnixCalls.NoFile or UnixCalls.NoFolder ? null
            : throw UnixCalls.Failure();
    }

    /// <summary>Whether the content of a file, or the list of a folder, is only in the cloud.</summary>
    /// <param name="status">What <see cref="StatusOfName"/> gives; the flags are a number at 116.</param>
    internal static bool IsAbsent(byte[] status)
    {
        const uint withoutData = 0x40000000;
        return (BitConverter.ToUInt32(status, 116) & withoutData) != 0;
    }

    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOfNameOnArm(byte[] path, [Out] byte[] status);

    [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOfNameOnIntel(byte[] path, [Out] byte[] status);

    /// <summary>
    /// The mounts as <see cref="MacMounts.Read"/> takes them, from the memory of the kernel. No mount is asked
    /// for news, which one whose computer is gone would not answer.
    /// </summary>
    /// <exception cref="IOException">The system does not tell, or there are too many.</exception>
    internal static ReadOnlySpan<byte> Mounts()
    {
        const int withoutAsking = 2;
        const int most = 1 << 13;
        // A full list can be cut, as mounts come at any time.
        for (var room = 1 << 6; room <= most; room *= 2)
        {
            var list = new byte[room * MacMounts.Size];
            var count =
                RuntimeInformation.ProcessArchitecture == Architecture.X64
                    ? MountsOnIntel(list, list.Length, withoutAsking)
                    : MountsOnArm(list, list.Length, withoutAsking);
            if (count < 0)
            {
                throw UnixCalls.Failure();
            }
            if (count < room)
            {
                return list.AsSpan(0, count * MacMounts.Size);
            }
        }
        throw new IOException("Too many mounts.");
    }

    [DllImport("libc", EntryPoint = "getfsstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MountsOnArm([Out] byte[] list, int length, int flags);

    [DllImport("libc", EntryPoint = "getfsstat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MountsOnIntel([Out] byte[] list, int length, int flags);

    [DllImport("libc", EntryPoint = "acl_set_fd", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int SetList(int number, nint list);

    [DllImport("libc", EntryPoint = "acl_init", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint CreateList(int entries);

    [DllImport("libc", EntryPoint = "acl_free", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Free(nint list);

    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOnArm(int number, [Out] byte[] status);

    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOnIntel(int number, [Out] byte[] status);
}
