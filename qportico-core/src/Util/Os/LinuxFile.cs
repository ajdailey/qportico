using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QPortico.Core.Util.Os;

/// <summary>The calls of Linux.</summary>
internal class LinuxFile : UnixFile
{
    // O_CLOEXEC, O_NONBLOCK, O_NOCTTY.
    private protected override int OpenFlags => 0x80000 | 0x800 | 0x100;

    // O_PATH.
    private protected override int NameOnly => 0x200000;

    /// <summary>
    /// By <c>statx</c>, whose structure is the same on every processor: the owner is at
    /// 20, the group at 24, the mode is a number of 16 bits at 28, the device is at 136, and a device has its own
    /// number in two fields at 128 and 132.
    /// </summary>
    private protected override UnixStatus? StatusOf(int number)
    {
        const int emptyPath = 0x1000;
        // Kind, mode, owner and group.
        const uint wanted = 0x1B;
        var status = new byte[256];
        return StatX(number, [0], emptyPath, wanted, status) < 0
            ? null
            : new UnixStatus(
                BitConverter.ToUInt16(status, 28),
                (BitConverter.ToUInt32(status, 128), BitConverter.ToUInt32(status, 132)) == (1, 3),
                BitConverter.ToUInt32(status, 20),
                BitConverter.ToUInt32(status, 24),
                BitConverter.ToInt64(status, 136)
            );
    }

    /// <summary>The system keeps a list that says no more than the mode in the mode alone.</summary>
    internal override bool HasAccessList(SafeFileHandle handle)
    {
        const int noData = 61;
        const int noSupport = 95;
        if (
            GetAttribute(UnixCalls.Number(handle), "system.posix_acl_access\0"u8.ToArray(), 0, 0)
            >= 0
        )
        {
            return true;
        }
        return Marshal.GetLastPInvokeError() is noData or noSupport
            ? false
            : throw UnixCalls.Failure();
    }

    [DllImport("libc", EntryPoint = "fgetxattr", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint GetAttribute(int number, byte[] name, nint value, nuint size);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatX(
        int folder,
        byte[] path,
        int flags,
        uint mask,
        [Out] byte[] status
    );
}
