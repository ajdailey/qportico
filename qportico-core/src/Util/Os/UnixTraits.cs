using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using QPortico.Core.IO;

namespace QPortico.Core.Util.Os;

/// <summary>What Linux and macOS share: file modes.</summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "OsTraits.Current creates these classes on Linux and macOS only."
)]
public abstract class UnixTraits : OsTraits
{
    private const UnixFileMode _file = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode _folder = _file | UnixFileMode.UserExecute;

    /// <summary>Read, write and execute for all, without the bits that lend an account's rights.</summary>
    private const UnixFileMode _permissions = (UnixFileMode)0b111_111_111;

    private const UnixFileMode _others =
        UnixFileMode.GroupRead
        | UnixFileMode.GroupWrite
        | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead
        | UnixFileMode.OtherWrite
        | UnixFileMode.OtherExecute;

    /// <summary>
    /// The file systems that show made-up rights: FAT, NTFS, and the drives of Windows hosts. An
    /// <c>sshfs</c> or an encrypted folder is a <c>fuse.*</c> of its own and shows the real ones.
    /// </summary>
    private static readonly HashSet<string> _withoutRights = new(StringComparer.OrdinalIgnoreCase)
    {
        "msdos",
        "vfat",
        "fat",
        "exfat",
        "ntfs",
        "ntfs3",
        "fuseblk",
        "cifs",
        "smb",
        "smb2",
        "smb3",
        "smbfs",
        "webdav",
        "9p",
        "v9fs",
        "vboxsf",
        "vmhgfs",
        "fuse.vmhgfs-fuse",
    };

    /// <summary>Never disposed: a registration nobody holds would end with the next collection.</summary>
    private static PosixSignalRegistration? _sizeLimit;

    /// <summary>The calls of the system that .NET does not have; Linux unless overridden.</summary>
    private protected virtual UnixFile Files { get; } = new LinuxFile();

    private protected virtual uint PeerOf(Socket socket) => UnixPeer.OnLinux(socket);

    /// <inheritdoc/>
    public override bool IsOwnPeer(Socket socket) => IsTrusted(PeerOf(socket), UnixPeer.Account());

    internal static bool IsTrusted(uint peer, uint account) => peer == account || peer == 0;

    /// <summary>
    /// Any right of the group or of others, as OpenSSH counts. An access list of Linux shows in the rights of the
    /// group; one of macOS does not show.
    /// </summary>
    /// <param name="mode">The file's mode.</param>
    /// <param name="fileSystem">The name of its file system.</param>
    internal static OtherReaders ReadersOf(UnixFileMode mode, string fileSystem) =>
        (mode & _others) == 0 ? OtherReaders.None
        : _withoutRights.Contains(fileSystem) ? OtherReaders.Unknown
        : OtherReaders.Some;

    /// <inheritdoc/>
    public override FileStream OpenExisting(string path, FileAccess access, FileShare share) =>
        Files.Open(path, access, share);

    /// <summary>
    /// Locks, a busy file, and one that another computer replaced. Everything else, such as a fault of the
    /// drive or missing rights, stays.
    /// </summary>
    /// <param name="failure">What the operation threw.</param>
    public override bool CanBeHeld(Exception failure) =>
        failure
            is IOException
            {
                HResult: UnixCalls.LinuxHeld
                    or UnixCalls.MacHeld
                    or UnixCalls.Busy
                    or UnixCalls.RunningProgram
                    or UnixCalls.LinuxReplaced
                    or UnixCalls.MacReplaced
            };

    /// <inheritdoc/>
    public override void RequireRegularFile(FileStream file) =>
        Files.RequireFile(file.SafeFileHandle);

    /// <inheritdoc/>
    public override OtherReaders ReadersOf(FileStream file, string path) =>
        ReadersOf(File.GetUnixFileMode(file.SafeFileHandle), new DriveInfo(path).DriveFormat);

    /// <inheritdoc/>
    public override OtherWriters WritersOf(FileStream file)
    {
        var status = Files.Status(file.SafeFileHandle);
        var writers = WritersOf(status, UnixPeer.Account());
        // With a list, the right of the group in the mode is the most that any account in the list can have.
        return
            writers == OtherWriters.None
            && ((UnixFileMode)status.Mode).HasFlag(UnixFileMode.GroupWrite)
            && Files.HasAccessList(file.SafeFileHandle)
            ? OtherWriters.Some
            : writers;
    }

    /// <summary>
    /// Decides from the owner and the mode. The group may write when it has the number of the owner: many
    /// systems give each user a group of his own.
    /// </summary>
    /// <param name="status">The open file.</param>
    /// <param name="account">The number of the account the program runs as.</param>
    internal static OtherWriters WritersOf(UnixStatus status, uint account)
    {
        var mode = (UnixFileMode)(status.Mode & 0b111_111_111);
        return !IsTrusted(status.Owner, account) ? OtherWriters.ForeignOwner
            : mode.HasFlag(UnixFileMode.OtherWrite)
            || (mode.HasFlag(UnixFileMode.GroupWrite) && status.Group != status.Owner)
                ? OtherWriters.Some
            : OtherWriters.None;
    }

    /// <inheritdoc/>
    public override bool IsFileName(string name) =>
        name is not ("" or "." or "..") && !name.AsSpan().ContainsAny('/', '\0');

    /// <summary>
    /// None: .NET takes an exclusive advisory lock only for this value, and only .NET programs
    /// honor the lock.
    /// </summary>
    public override FileShare SingleWriter => FileShare.None;

    /// <summary>Read: .NET takes a shared advisory lock for it, which no other program notices.</summary>
    public override FileShare Reader => FileShare.Read;

    /// <inheritdoc/>
    public override string ComputerSshFolder => "/etc/ssh";

    /// <inheritdoc/>
    public override uint? UserNumber => UnixPeer.Account();

    /// <inheritdoc/>
    public override bool HasSshAgent(Func<string, string?> environment) =>
        File.Exists(environment("SSH_AUTH_SOCK"));

    /// <inheritdoc/>
    public override void MoveFile(string source, string target, TimeSpan patience) =>
        File.Move(source, target, overwrite: true);

    /// <inheritdoc/>
    public override void DeleteFile(string path, TimeSpan patience) => File.Delete(path);

    /// <summary>Tells whether a file was not created because something has the name.</summary>
    /// <param name="failure">What the creation threw.</param>
    internal static bool IsTaken(Exception failure) =>
        failure is IOException { HResult: UnixCalls.IsThere };

    /// <summary>.NET passes the number of the system on: no space, and the quota on Linux and macOS.</summary>
    /// <param name="failure">What the write threw.</param>
    public override bool IsDiskFull(Exception failure) =>
        failure is IOException { HResult: 28 or 122 or 69 };

    /// <inheritdoc/>
    public override void SurviveSizeLimit()
    {
        // SIGXFSZ, which has no name in .NET.
        const PosixSignal sizeLimit = (PosixSignal)25;
        _sizeLimit ??= PosixSignalRegistration.Create(sizeLimit, signal => signal.Cancel = true);
    }

    /// <inheritdoc/>
    public override void CreateOwnerOnlyFolder(string path)
    {
        var missing = new Stack<string>();
        // A full path ends at the root, which exists; a relative one would not end.
        for (
            var part = Path.GetFullPath(path);
            !Directory.Exists(part);
            part = Path.GetDirectoryName(part)!
        )
        {
            missing.Push(part);
        }
        // One call for all would give the mode to the last one only.
        foreach (var part in missing)
        {
            CreateFolder(part);
        }
    }

    /// <summary>Creates one folder in an existing one.</summary>
    /// <param name="path">The folder.</param>
    private protected virtual void CreateFolder(string path) =>
        Directory.CreateDirectory(path, _folder);

    /// <inheritdoc/>
    public override void MakeOwnerOnly(string path)
    {
        if ((File.GetUnixFileMode(path) & ~_folder) != 0)
        {
            File.SetUnixFileMode(path, _folder);
        }
    }

    /// <summary>How often the name may come or go between two tries.</summary>
    private const int _opens = 10;

    /// <inheritdoc/>
    /// <remarks>
    /// .NET only creates, where nothing has the name. Its open of a pipe waits for the other end, and a look
    /// before it could be at another file than the one it opens.
    /// </remarks>
    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
    {
        var mode = options.Mode;
        for (var left = _opens; mode != FileMode.CreateNew; left--)
        {
            try
            {
                return OpenAsItIs(path, mode, options);
            }
            catch (Exception e)
                when (IsMissing(e) && mode is not (FileMode.Open or FileMode.Truncate))
            {
                // The next step creates it.
            }
            try
            {
                return CreateOwnerOnly(WhereMade(path), options);
            }
            catch (Exception e) when (IsTaken(e) && left > 0)
            {
                // Somebody created it since.
            }
        }
        return CreateOwnerOnly(path, options);
    }

    /// <summary>
    /// The place where the system would make a missing file: a link to one has the name. The system resolves
    /// each folder, as .NET takes ".." out of the text.
    /// </summary>
    private string WhereMade(string path)
    {
        if (!path.StartsWith('/'))
        {
            path = $"{Environment.CurrentDirectory}/{path}";
        }
        // The open before has refused a circle, and one that is new gives a name that is taken.
        for (var left = SafePath.MostLinks; left > 0; left--)
        {
            if (new FileInfo(path).LinkTarget is not { } target)
            {
                break;
            }
            if (!target.StartsWith('/'))
            {
                target = $"{Path.GetDirectoryName(path)}/{target}";
            }
            path = $"{FolderOf(target)}/{Path.GetFileName(target)}";
        }
        return path;
    }

    /// <summary>The folder of a path, without links and "..".</summary>
    /// <exception cref="DirectoryNotFoundException">
    /// The path passes a missing folder, also one that a ".." takes out of the text.
    /// </exception>
    private string FolderOf(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        try
        {
            Files.RequireThere(folder);
        }
        catch (FileNotFoundException)
        {
            throw new DirectoryNotFoundException("A link leads through a missing folder.");
        }
        return SafePath.FollowLinks(folder);
    }

    private FileStream OpenAsItIs(string path, FileMode mode, FileStreamOptions options)
    {
        var file = OpenExisting(path, options.Access, options.Share);
        try
        {
            switch (mode)
            {
                case FileMode.Open or FileMode.OpenOrCreate:
                    break;
                case FileMode.Append:
                    file.Seek(0, SeekOrigin.End);
                    break;
                default:
                    file.SetLength(0);
                    break;
            }
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Creates a file, which has the mode from the start.</summary>
    /// <param name="path">A path that nothing has.</param>
    /// <param name="options">How to open it; gets mode and rights.</param>
    private protected virtual FileStream CreateOwnerOnly(string path, FileStreamOptions options)
    {
        (options.Mode, options.UnixCreateMode) = (FileMode.CreateNew, _file);
        return new FileStream(path, options);
    }

    /// <inheritdoc/>
    public override FileStream CreateWithFolderAccess(string path, string replaced)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            // Else the dispose repeats a write that failed, and can hide that the drive is full.
            BufferSize = 0,
        };
        var old = new FileInfo(replaced);
        // A link is replaced itself, and its own bits are those of no file.
        if (!old.Exists || old.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return new FileStream(path, options);
        }
        // Closed to others until it has the old bits, so nobody opens it who could not read the old file.
        var stream = OpenOwnerOnly(path, options);
        try
        {
            File.SetUnixFileMode(stream.SafeFileHandle, old.UnixFileMode & _permissions);
            return stream;
        }
        catch
        {
            stream.Dispose();
            File.Delete(path);
            throw;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// It follows the links as the system would, and asks the list of mounts before it touches a folder: a
    /// share whose computer is gone answers nothing, and one of autofs is mounted by the first use.
    /// </remarks>
    public override bool IsOnNetwork(string path)
    {
        try
        {
            return UnixPath.LeadsToShare(path, ShareList(), LinkOf);
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The last is for a path that is no text. What nobody can judge counts.
            return true;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// It writes nothing. The list of mounts tells the drive, as these drives report no failure when a mode is
    /// set: they ignore it.
    /// </remarks>
    public override bool StoresAccess(string folder)
    {
        try
        {
            return UnixPath.Reach(folder, ShareList(), LinkOf) is not { } place
                || !IsOpenDrive(Files.StatusOf(place));
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Nothing is known against the drive.
            return true;
        }
    }

    /// <summary>
    /// Tells whether a folder is on a drive that stores no access rights and is open to other accounts.
    /// </summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    private protected virtual bool IsOpenDrive(UnixStatus folder) =>
        new LinuxMounts(MountList()).IsOpenDrive(folder);

    /// <summary>The mounts of Linux as <see cref="LinuxMounts"/> takes them.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    private protected virtual string MountList() => File.ReadAllText("/proc/self/mountinfo");

    /// <summary>Where a link leads, empty for what is no link, and null for nothing.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not look into the folder.</exception>
    private protected virtual string? LinkOf(string path)
    {
        // It asks for the link alone. Every other question of .NET goes to where a link leads too.
        if (new FileInfo(path).LinkTarget is { } target)
        {
            return target;
        }
        try
        {
            File.GetAttributes(path);
            return "";
        }
        catch (Exception e) when (IsMissing(e))
        {
            // The answer asked for.
            return null;
        }
    }

    /// <summary>
    /// Reads the mounts of the system. The answer tells whether a folder is the root of one that can
    /// contact another computer.
    /// </summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    private protected virtual Func<string, bool> ShareList() =>
        new LinuxMounts(MountList()).IsShare;

    /// <inheritdoc/>
    public override string? FindProgram(string name, string? folders, out bool isBatch)
    {
        isBatch = false;
        return FindFile(name, folders, "").FirstOrDefault(IsProgram);
    }

    private static bool IsProgram(string path) =>
        File.Exists(path)
        && (
            File.GetUnixFileMode(path)
            & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)
        ) != 0;

    /// <summary>The numbers of the system for the start of a program; Linux unless overridden.</summary>
    private protected virtual UnixSpawn Spawn => UnixSpawn.Linux;

    /// <inheritdoc/>
    public override LocalProgram StartProgram(ProgramStart start) =>
        UnixProgram.Start(start, Spawn);
}
