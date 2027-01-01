using System.Runtime.InteropServices;

namespace QPortico.Core.Util.Os;

/// <summary>The calls that start and end a program on Linux and macOS, with the numbers that differ.</summary>
/// <param name="Flags">For the start: a session of its own, every signal as usual, none held back.</param>
/// <param name="LeaveEnded">Keeps an ended program, so that nothing else gets its number.</param>
/// <param name="ClosesFiles">The flags already close every file but the three.</param>
internal sealed record UnixSpawn(short Flags, int LeaveEnded, bool ClosesFiles)
{
    internal const int HangUp = 1;
    internal const int KillNow = 9;

    /// <summary>For the options of a wait: do not wait.</summary>
    internal const int AtOnce = 1;

    /// <summary>For the options of a wait: a program that has ended.</summary>
    internal const int HasEnded = 4;

    /// <summary>For a wait: the number is one program's.</summary>
    internal const int OneProgram = 1;

    /// <summary>
    /// More than the structures for a start take: glibc has 336 bytes at most, musl the same, and macOS a pointer.
    /// </summary>
    internal const int StructureBytes = 1024;

    // POSIX_SPAWN_SETSIGDEF, POSIX_SPAWN_SETSIGMASK.
    private const short _signals = 0x04 | 0x08;

    // POSIX_SPAWN_SETSID; WNOWAIT.
    internal static UnixSpawn Linux { get; } =
        new(_signals | 0x80, 0x0100_0000, ClosesFiles: false);

    // POSIX_SPAWN_SETSID, POSIX_SPAWN_CLOEXEC_DEFAULT; WNOWAIT.
    internal static UnixSpawn Mac { get; } =
        new(_signals | 0x0400 | 0x4000, 0x20, ClosesFiles: true);

    /// <summary>Returns the number of a failure, unlike the calls below it.</summary>
    [DllImport("libc", EntryPoint = "posix_spawn")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int Start(
        out int number,
        byte[] path,
        nint actions,
        nint attributes,
        nint[] arguments,
        nint[] environment
    );

    [DllImport("libc", EntryPoint = "posix_spawn_file_actions_init")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int CreateActions(nint actions);

    [DllImport("libc", EntryPoint = "posix_spawn_file_actions_destroy")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int FreeActions(nint actions);

    [DllImport("libc", EntryPoint = "posix_spawn_file_actions_adddup2")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int AddFile(nint actions, int from, int to);

    /// <summary>Closes every file from a number on. In glibc since 2.34, and not in macOS.</summary>
    [DllImport("libc", EntryPoint = "posix_spawn_file_actions_addclosefrom_np")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int AddCloseFrom(nint actions, int from);

    /// <summary>In glibc since 2.29, in macOS since 10.15.</summary>
    [DllImport("libc", EntryPoint = "posix_spawn_file_actions_addchdir_np")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int AddFolder(nint actions, byte[] path);

    [DllImport("libc", EntryPoint = "posix_spawnattr_init")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int CreateAttributes(nint attributes);

    [DllImport("libc", EntryPoint = "posix_spawnattr_destroy")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int FreeAttributes(nint attributes);

    [DllImport("libc", EntryPoint = "posix_spawnattr_setflags")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int SetFlags(nint attributes, short flags);

    [DllImport("libc", EntryPoint = "posix_spawnattr_setsigdefault")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int SetUsualSignals(nint attributes, byte[] signals);

    [DllImport("libc", EntryPoint = "posix_spawnattr_setsigmask")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int SetHeldSignals(nint attributes, byte[] signals);

    [DllImport("libc", EntryPoint = "sigfillset")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int FillSignals([In, Out] byte[] signals);

    /// <summary>Sends a signal; a negative number means a group.</summary>
    [DllImport("libc", EntryPoint = "kill")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int Signal(int number, int signal);

    /// <summary>Looks whether a program has ended. The first number of the information is 0 when it has not.</summary>
    [DllImport("libc", EntryPoint = "waitid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int Look(
        int kind,
        uint number,
        [In, Out] byte[] information,
        int options
    );

    /// <summary>Frees the number of an ended program.</summary>
    [DllImport("libc", EntryPoint = "waitpid", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int Take(int number, out int status, int options);
}
