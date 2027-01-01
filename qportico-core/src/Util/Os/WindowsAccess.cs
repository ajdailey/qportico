using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace QPortico.Core.Util.Os;

/// <summary>
/// Windows access lists. What the program creates gets a list of its own, so it does not depend on
/// the folder it is in. A move within a drive keeps the list.
/// </summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Only WindowsTraits calls this class."
)]
internal static class WindowsAccess
{
    /// <summary>The volume keeps and enforces access lists.</summary>
    private const uint _persistentLists = 0x8;

    /// <summary>A file or a folder, and not a pipe, a socket or a device.</summary>
    private const uint _disk = 1;

    private const int _deviceInformation = 4; // FileFsDeviceInformation
    private const uint _nullDevice = 0x15; // FILE_DEVICE_NULL

    private const int _longestPath = 32768;

    private static readonly Lazy<string> _account = new(() =>
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!.Value;
    });

    /// <summary>
    /// Describes a list in Windows' text form: nothing is inherited (<c>P</c>), and the system, the
    /// administrators and the account have full access. A folder passes the list on.
    /// </summary>
    /// <param name="account">The account's security identifier.</param>
    /// <param name="isFolder">True for a folder.</param>
    internal static string OwnerOnly(string account, bool isFolder)
    {
        var passedOn = isFolder ? "OICI" : "";
        return "D:P"
            + string.Concat(
                new[] { "SY", "BA", account }.Select(who => $"(A;{passedOn};FA;;;{who})")
            );
    }

    /// <summary>Creates a folder and its missing parents; an existing one keeps its list.</summary>
    internal static void CreateFolder(string path)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(
            OwnerOnly(_account.Value, isFolder: true),
            AccessControlSections.Access
        );
        security.CreateDirectory(path);
    }

    /// <summary>Opens a file; only one it creates gets the list.</summary>
    internal static FileStream Open(string path, FileStreamOptions options)
    {
        var security = new FileSecurity();
        security.SetSecurityDescriptorSddlForm(
            OwnerOnly(_account.Value, isFolder: false),
            AccessControlSections.Access
        );
        var appends = options.Mode == FileMode.Append;
        var stream = new FileInfo(path).Create(
            appends ? FileMode.OpenOrCreate : options.Mode,
            options.Access switch
            {
                FileAccess.Read => FileSystemRights.Read,
                FileAccess.Write => FileSystemRights.Write,
                _ => FileSystemRights.Read | FileSystemRights.Write,
            },
            options.Share,
            // This call refuses 0; 1 turns the buffer off too.
            Math.Max(1, options.BufferSize),
            options.Options,
            security
        );
        try
        {
            if (appends)
            {
                // The call opens the file at its start in this mode too.
                stream.Seek(0, SeekOrigin.End);
            }
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Gives a folder the list of one the program creates, unless it has that already.</summary>
    internal static void MakeOwnerOnly(string path)
    {
        var folder = new DirectoryInfo(path);
        var wanted = OwnerOnly(_account.Value, isFolder: true);
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(wanted, AccessControlSections.Access);
        var now = folder.GetAccessControl(AccessControlSections.Access);
        if (Text(now) != Text(security))
        {
            folder.SetAccessControl(security);
        }
    }

    private static string Text(FileSystemSecurity security) =>
        security.GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    /// <summary>
    /// Asks the volume of a folder, or of the nearest parent that exists. True when it does not
    /// answer, as nothing is known against it.
    /// </summary>
    internal static bool IsStored(string folder)
    {
        var existing = folder;
        while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is { } parent)
        {
            existing = parent;
        }
        var volume = new char[_longestPath];
        return !GetVolumePathName(existing, volume, volume.Length)
            || !GetVolumeInformation(
                new string(volume, 0, Array.IndexOf(volume, '\0')),
                0,
                0,
                0,
                0,
                out var flags,
                0,
                0
            )
            || (flags & _persistentLists) != 0;
    }

    /// <summary>
    /// What a drive letter or a volume stands for, by the names the system keeps in memory. That asks no
    /// drive and no share.
    /// </summary>
    /// <param name="name">As <c>C:</c> or <c>Volume{...}</c>.</param>
    /// <returns>Null when nothing has the name.</returns>
    /// <exception cref="IOException">The system does not tell.</exception>
    internal static string? DeviceOf(string name)
    {
        const int noFile = 2;
        var target = new char[_longestPath];
        return QueryDosDevice(name, target, target.Length) != 0
                // The first is in effect, before those it hides.
                ? new string(target, 0, Array.IndexOf(target, '\0'))
            : Marshal.GetLastPInvokeError() == noFile ? null
            : throw new IOException("The system does not tell what the drive is.");
    }

    /// <summary>Where a link or junction leads, as <see cref="WindowsLink.TargetOf"/> says.</summary>
    /// <param name="path">The path, whose folder is on this computer and reached by no link.</param>
    /// <returns>Null when nothing has the name.</returns>
    /// <exception cref="IOException">Nobody can tell.</exception>
    internal static string? LinkOf(string path)
    {
        const uint linkItself = 0x00200000;
        const uint withoutFetching = 0x00100000;
        // Before the open, which can fetch the content.
        if (ListedAttributes(path) is not { } listed)
        {
            return null;
        }
        WindowsLink.RequireContent(listed);
        using var handle = OpenName(path, linkItself | withoutFetching);
        if (handle.IsInvalid)
        {
            return IsNothing(Marshal.GetLastPInvokeError())
                ? null
                : throw new IOException("The path cannot be opened.");
        }
        var about = new uint[13];
        if (!GetFileInformationByHandle(handle, about))
        {
            throw new IOException("The system does not tell what the path is.");
        }
        return WindowsLink.TargetOf(about[0], () => ReparsePoint(handle));
    }

    /// <summary>The attributes a file or folder has in the list of its folder; null when it is not there.</summary>
    private static uint? ListedAttributes(string path)
    {
        // The attributes come first.
        var found = new byte[592];
        var search = FindFirstFile(path, found);
        if (search == -1)
        {
            return IsNothing(Marshal.GetLastPInvokeError())
                ? null
                : throw new IOException("The folder cannot be listed.");
        }
        _ = FindClose(search);
        return BitConverter.ToUInt32(found);
    }

    /// <summary>No file, no folder, or a file in the place of the folder.</summary>
    private static bool IsNothing(int error) => error is 2 or 3 or 267;

    private static byte[] ReparsePoint(SafeFileHandle file)
    {
        const uint getReparsePoint = 0x000900A8;
        var data = new byte[WindowsLink.Longest];
        return DeviceIoControl(file, getReparsePoint, 0, 0, data, data.Length, out var length, 0)
            ? data[..length]
            : throw new IOException("The link cannot be read.");
    }

    /// <summary>Opens the name of a file or folder, which holds nobody up.</summary>
    /// <param name="path">The path.</param>
    /// <param name="more">Further flags.</param>
    private static SafeFileHandle OpenName(string path, uint more = 0)
    {
        const uint folderToo = 0x02000000;
        const uint openExisting = 3;
        return CreateFile(
            path,
            0,
            FileShare.ReadWrite | FileShare.Delete,
            0,
            openExisting,
            folderToo | more,
            0
        );
    }

    internal static bool IsOnDisk(SafeFileHandle file) => GetFileType(file) == _disk;

    /// <summary>Whether an open file is <c>NUL</c>. False when the system does not say.</summary>
    internal static bool IsNullDevice(SafeFileHandle file)
    {
        // The type of the device, then its characteristics.
        var device = new uint[2];
        return QueryVolume(
                file,
                new nint[2],
                device,
                device.Length * sizeof(uint),
                _deviceInformation
            ) == 0
            && device[0] == _nullDevice;
    }

    /// <summary>See <see cref="WindowsReaders.HasOthers"/>. A file without a list is open to everyone.</summary>
    internal static bool HasOtherReaders(FileStream file)
    {
        var security = file.GetAccessControl();
        return WindowsReaders.HasOthers(Entries(security), Owner(security), _account.Value);
    }

    /// <summary>See <see cref="WindowsReaders.Writers"/>. A file without a list is open to everyone.</summary>
    internal static OtherWriters WritersOf(FileStream file)
    {
        var security = file.GetAccessControl();
        return WindowsReaders.Writers(Entries(security), Owner(security), _account.Value);
    }

    private static string? Owner(FileSecurity security) =>
        security.GetOwner(typeof(SecurityIdentifier))?.Value;

    private static IEnumerable<WindowsAccessEntry> Entries(FileSecurity security) =>
        security
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => new WindowsAccessEntry(
                rule.IdentityReference.Value,
                (int)rule.FileSystemRights,
                rule.AccessControlType == AccessControlType.Allow,
                rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)
            ));

    [DllImport(
        "kernel32.dll",
        EntryPoint = "QueryDosDeviceW",
        CharSet = CharSet.Unicode,
        SetLastError = true
    )]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint QueryDosDevice(string name, [Out] char[] target, int length);

    [DllImport(
        "kernel32.dll",
        EntryPoint = "FindFirstFileW",
        CharSet = CharSet.Unicode,
        SetLastError = true
    )]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint FindFirstFile(string path, [Out] byte[] found);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(nint search);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle file,
        uint operation,
        nint input,
        int inputLength,
        [Out] byte[] output,
        int outputLength,
        out int length,
        nint overlapped
    );

    [DllImport(
        "kernel32.dll",
        EntryPoint = "CreateFileW",
        CharSet = CharSet.Unicode,
        SetLastError = true
    )]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(
        string path,
        uint access,
        FileShare share,
        nint security,
        uint mode,
        uint flags,
        nint template
    );

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, [Out] uint[] about);

    [DllImport("kernel32.dll", EntryPoint = "GetFileType")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(SafeFileHandle file);

    /// <summary>The second value gets the status and the count of bytes, each as wide as an address.</summary>
    [DllImport("ntdll.dll", EntryPoint = "NtQueryVolumeInformationFile")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int QueryVolume(
        SafeFileHandle file,
        [Out] nint[] result,
        [Out] uint[] information,
        int length,
        int kind
    );

    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(
        string path,
        [Out] char[] volume,
        int volumeLength
    );

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(
        string volume,
        nint name,
        int nameLength,
        nint serialNumber,
        nint longestName,
        out uint flags,
        nint fileSystem,
        int fileSystemLength
    );
}
