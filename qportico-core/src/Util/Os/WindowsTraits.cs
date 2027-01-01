using System.Buffers;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using QPortico.Core.IO;

namespace QPortico.Core.Util.Os;

/// <summary>Windows: the roaming application data folder.</summary>
public sealed class WindowsTraits : OsTraits
{
    /// <summary>The error 231, which only a pipe gives, when another program is connected to it.</summary>
    private const int _allPipesBusy = unchecked((int)0x800700E7);

    private static readonly SearchValues<char> _notInNames = SearchValues.Create("<>:\"/\\|?*");

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home)
    {
        var appData = environment("APPDATA");
        // A relative value would depend on the folder the program starts in.
        var root = Path.IsPathFullyQualified(appData ?? "")
            ? appData!
            : Path.Combine(home, "AppData", "Roaming");
        return Path.Combine(root, "QPortico");
    }

    /// <summary>
    /// Keeps the heap out of the reports of Windows Error Reporting for this process, which it makes after an error in
    /// native code. Nothing is stored in the account.
    /// </summary>
    /// <returns>Why the system refused, or null.</returns>
    public override string? KeepOutOfDumps()
    {
        const int noHeap = 1;
        var result = WerSetFlags(noHeap);
        return result == 0 ? null : $"error 0x{result:X8}";
    }

    /// <inheritdoc/>
    public override void EndAfterError(string text) => WindowsEnd.Now(text);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WerSetFlags(int flags);

    /// <inheritdoc/>
    public override IReadOnlyList<string> TerminalFonts { get; } =
    ["Cascadia Mono", "Consolas", "Courier New"];

    /// <inheritdoc/>
    public override WindowPreview WindowPreview => WindowPreview.Taskbar;

    /// <inheritdoc/>
    public override KeyboardSource KeyboardSource => KeyboardSource.Windows;

    /// <inheritdoc/>
    public override string SshAgentPipe => "openssh-ssh-agent";

    /// <inheritdoc/>
    public override StringComparer VariableNames => StringComparer.OrdinalIgnoreCase;

    /// <inheritdoc/>
    public override string ComputerSshFolder =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ssh"
        );

    /// <inheritdoc/>
    public override void KeepAddress(Socket socket) => socket.ExclusiveAddressUse = true;

    /// <summary>
    /// Reports the agent <c>SSH_AUTH_SOCK</c> names, or the system's OpenSSH agent. Its pipe is
    /// looked up in the list of pipes: a direct test would open a connection to it.
    /// </summary>
    /// <param name="environment">Reads an environment variable; null when unset.</param>
    public override bool HasSshAgent(Func<string, string?> environment) =>
        !string.IsNullOrEmpty(environment("SSH_AUTH_SOCK"))
        || Directory.EnumerateFiles(@"\\.\pipe\", SshAgentPipe).Any();

    /// <summary>
    /// Refuses a colon, which names a drive or a stream; a dot or blank at the end, which Windows
    /// drops; and a device name, which it recognizes before an extension too.
    /// </summary>
    /// <param name="name">The text.</param>
    public override bool IsFileName(string name) =>
        name.Length > 0
        && name[^1] is not ('.' or ' ')
        && !name.AsSpan().ContainsAny(_notInNames)
        && !name.AsSpan().ContainsAnyInRange('\0', '\x1F')
        && !IsDevice(name.Split('.')[0].TrimEnd(' ').ToUpperInvariant());

    private static bool IsDevice(string name) =>
        name
            is "CON"
                or "PRN"
                or "AUX"
                or "NUL"
                or "CONIN$"
                or "CONOUT$"
                or ['C', 'O', 'M', (>= '0' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3']
                or ['L', 'P', 'T', (>= '0' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3'];

    /// <inheritdoc/>
    public override FileShare SingleWriter => FileShare.Read;

    /// <summary>
    /// All: a lock is mandatory here, and less would make another program's write or
    /// <see cref="File.Replace(string, string, string)"/> fail. A plain move over the file fails anyway.
    /// </summary>
    public override FileShare Reader => FileShare.ReadWrite | FileShare.Delete;

    /// <inheritdoc/>
    public override void MoveFile(string source, string target, TimeSpan patience) =>
        Retry(() => File.Move(source, target, overwrite: true), patience);

    /// <inheritdoc/>
    public override void DeleteFile(string path, TimeSpan patience) =>
        Retry(() => File.Delete(path), patience);

    /// <summary>The errors 39, 112 and 1295: two for a full drive, one for the quota.</summary>
    /// <param name="failure">What the write threw.</param>
    public override bool IsDiskFull(Exception failure) =>
        failure is IOException
        && unchecked((uint)failure.HResult) is 0x80070027 or 0x80070070 or 0x8007050F;

    /// <inheritdoc/>
    public override void CreateOwnerOnlyFolder(string path) => WindowsAccess.CreateFolder(path);

    /// <inheritdoc/>
    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options) =>
        WindowsAccess.Open(path, options);

    /// <inheritdoc/>
    public override void MakeOwnerOnly(string path)
    {
        if (WindowsAccess.IsStored(path))
        {
            WindowsAccess.MakeOwnerOnly(path);
        }
    }

    /// <inheritdoc/>
    public override void KeepHidden(string replaced, string path)
    {
        try
        {
            if (File.GetAttributes(replaced).HasFlag(FileAttributes.Hidden))
            {
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
            }
        }
        catch (Exception e) when (IsMissing(e))
        {
            // The first save.
        }
    }

    /// <summary>
    /// The errors 32 and 33 for a file another program has open or locked, 303 for one that goes when its
    /// last holder closes it, and 1224 for one that is mapped into memory. Access denied is what a deletion
    /// that waits for a holder gives as well. Every other error stays.
    /// </summary>
    /// <param name="failure">What the operation threw.</param>
    public override bool CanBeHeld(Exception failure) =>
        failure is UnauthorizedAccessException
        || failure is IOException
            && unchecked((uint)failure.HResult)
                is 0x80070020
                    or 0x80070021
                    or 0x8007012F
                    or 0x800704C8;

    /// <summary>
    /// An open waits for nothing here. .NET refuses some devices itself, and a pipe with another program at
    /// its end.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <param name="access">Reading, writing or both.</param>
    /// <param name="share">What others may do meanwhile.</param>
    public override FileStream OpenExisting(string path, FileAccess access, FileShare share)
    {
        FileStream file;
        try
        {
            file = new FileStream(path, FileMode.Open, access, share, bufferSize: 0);
        }
        catch (Exception e)
            when (e is NotSupportedException or IOException { HResult: _allPipesBusy })
        {
            throw new NotAFileException();
        }
        try
        {
            RequireRegularFile(file);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public override void RequireRegularFile(FileStream file)
    {
        if (!WindowsAccess.IsOnDisk(file.SafeFileHandle))
        {
            throw new NotAFileException(WindowsAccess.IsNullDevice(file.SafeFileHandle));
        }
    }

    /// <inheritdoc/>
    public override OtherReaders ReadersOf(FileStream file, string path) =>
        !WindowsAccess.IsStored(Path.GetDirectoryName(Path.GetFullPath(path))!)
            ? OtherReaders.Unknown
        : WindowsAccess.HasOtherReaders(file) ? OtherReaders.Some
        : OtherReaders.None;

    /// <inheritdoc/>
    public override OtherWriters WritersOf(FileStream file) => WindowsAccess.WritersOf(file);

    /// <inheritdoc/>
    public override FileStream CreateWithFolderAccess(string path, string replaced) =>
        new(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                // Else the dispose repeats a write that failed, and can hide that the drive is full.
                BufferSize = 0,
            }
        );

    /// <inheritdoc/>
    public override bool StoresAccess(string folder) =>
        IsOnNetwork(folder) || WindowsAccess.IsStored(folder);

    /// <inheritdoc/>
    /// <remarks>
    /// It follows links and junctions as the system would, one name at a time, and opens none of the places
    /// they lead to. A file whose content is only in the cloud counts too: its first use fetches it.
    /// </remarks>
    public override bool IsOnNetwork(string path)
    {
        try
        {
            return WindowsPath.LeadsToShare(
                path,
                WindowsAccess.DeviceOf,
                WindowsAccess.LinkOf,
                IsFileName
            );
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What nobody can judge counts.
            return true;
        }
    }

    /// <summary>
    /// Repeats an operation that a scanner, an indexer or a program about to end can block by
    /// holding the file. A held file reports either exception; a missing one does not come back.
    /// </summary>
    private void Retry(Action operation, TimeSpan patience)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception e) when (CanBeHeld(e) && Stopwatch.GetElapsedTime(start) < patience)
            {
                Thread.Sleep(20);
            }
        }
    }

    /// <inheritdoc/>
    public override bool HasBackslashPaths => true;

    /// <summary>
    /// Takes only <c>.exe</c> and <c>.com</c>, which the system starts itself. As <c>cmd.exe</c> does, it looks for each
    /// ending in one folder before it goes to the next.
    /// </summary>
    public override string? FindProgram(string name, string? folders, out bool isBatch)
    {
        var file = FindFile(name, folders, ".com", ".exe", ".bat", ".cmd")
            .FirstOrDefault(File.Exists);
        isBatch = file is not null && HasEnding(file, ".bat", ".cmd");
        return file is not null && HasEnding(file, ".com", ".exe") ? file : null;
    }

    private static bool HasEnding(string file, params string[] endings) =>
        endings.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public override LocalProgram StartProgram(ProgramStart start) => WindowsProgram.Start(start);
}
