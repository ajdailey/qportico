using System.Net.Sockets;
using System.Runtime.InteropServices;
using QPortico.Core.IO;

namespace QPortico.Core.Util.Os;

/// <summary>
/// The values and seams that differ by operating system. <see cref="Current"/> is the only place
/// that reads the running system's identity; tests create the class they need.
/// </summary>
public abstract class OsTraits
{
    private readonly Lazy<SecureKeyboard> _secureKeyboard;

    /// <summary>Creates the traits. It reads nothing from the system.</summary>
    protected OsTraits() =>
        _secureKeyboard = new Lazy<SecureKeyboard>(() => new SecureKeyboard(SecureInput));

    /// <summary>The traits of the running operating system.</summary>
    public static OsTraits Current { get; } = Detect();

    /// <summary>The per-user settings folder.</summary>
    /// <param name="environment">Reads an environment variable; null when unset.</param>
    /// <param name="home">The user's home folder.</param>
    public abstract string UserSettings(Func<string, string?> environment, string home);

    /// <summary>The folder with the computer's own OpenSSH configuration and known hosts.</summary>
    public abstract string ComputerSshFolder { get; }

    /// <summary>Compares the names of environment variables.</summary>
    public virtual StringComparer VariableNames => StringComparer.Ordinal;

    /// <summary>The user's number on this computer; null where the system has none, as on Windows.</summary>
    public virtual uint? UserNumber => null;

    /// <summary>The cursor that shows while the user waits for a background task.</summary>
    public virtual BusyCursor BusyCursor => BusyCursor.ArrowWithProgress;

    /// <summary>What the system shows of a window that is minimized or behind others.</summary>
    public virtual WindowPreview WindowPreview => WindowPreview.Desktop;

    /// <summary>Who knows what the keys of the keyboard type.</summary>
    public virtual KeyboardSource KeyboardSource => KeyboardSource.XServer;

    /// <summary>True where the system has a menu bar with an application menu, as macOS does.</summary>
    public virtual bool HasApplicationMenu => false;

    /// <summary>
    /// True where Cmd, not Ctrl, is the modifier of the program's keys and Option types characters,
    /// as on macOS.
    /// </summary>
    public virtual bool HasCommandKey => false;

    /// <summary>
    /// True where selected text goes to the primary selection, which a middle click pastes, as on
    /// Linux. It is apart from the clipboard.
    /// </summary>
    public virtual bool HasPrimarySelection => false;

    /// <summary>
    /// The clipboard's name for a PNG file. Null on Windows, where most programs take a bitmap and the toolkit
    /// makes the formats of one.
    /// </summary>
    public virtual string? PngClipboardType => null;

    /// <summary>
    /// True where the save dialog itself adds a missing extension, and so asks about the file that is
    /// replaced. On Linux the toolkit adds it after the question.
    /// </summary>
    public virtual bool SaveDialogAddsExtension => true;

    /// <summary>
    /// True where dead keys work only through an input method. Elsewhere a password field turns it
    /// off, so it cannot learn what is typed.
    /// </summary>
    public virtual bool DeadKeysNeedInputMethod => false;

    /// <summary>Keeps typed keys from other programs, where the system can. One for the program.</summary>
    public SecureKeyboard SecureKeyboard => _secureKeyboard.Value;

    /// <summary>The system's switch for <see cref="SecureKeyboard"/>.</summary>
    protected virtual ISecureInput SecureInput => new NoSecureInput();

    /// <summary>Fixed-width font families, the preferred one first.</summary>
    public abstract IReadOnlyList<string> TerminalFonts { get; }

    /// <summary>The default size of the terminal's text, in points.</summary>
    public virtual int TerminalFontPoints => 11;

    /// <summary>The length of a point in the toolkit's units: 1/96 inch, on macOS 1/72.</summary>
    public virtual double UnitsPerPoint => 96.0 / 72;

    /// <summary>
    /// The name of the pipe the system's SSH agent listens on, as on Windows; null where agents listen on
    /// a socket.
    /// </summary>
    public virtual string? SshAgentPipe => null;

    /// <summary>
    /// Tells whether the program at the other end of a connected local socket runs as this account or as
    /// root. False where agents do not listen on one, as on Windows.
    /// </summary>
    /// <param name="socket">The socket.</param>
    /// <exception cref="SocketException">The system does not say.</exception>
    public virtual bool IsOwnPeer(Socket socket) => false;

    /// <summary>
    /// Keeps other programs from listening at a part of the address the socket will listen at. Windows gives a
    /// second program one address of a socket that listens at all of them, unless the first one objects. Call it
    /// before the socket is bound.
    /// </summary>
    /// <remarks>
    /// No protection on macOS: there, a program of the same account that sets <c>SO_REUSEADDR</c> can listen at one
    /// IPv4 address of such a socket, and gets the connections to it. Another account is refused. Linux refuses both.
    /// </remarks>
    /// <param name="socket">A new socket.</param>
    /// <exception cref="SocketException">The system refuses.</exception>
    public virtual void KeepAddress(Socket socket) { }

    /// <summary>
    /// Whether a socket can listen at all addresses while another program listens at one of them. That program keeps
    /// the connections to its address, and the system reports nothing.
    /// </summary>
    public virtual bool HidesListeners => false;

    /// <summary>Reports whether an SSH agent can be reached. Reads the file system.</summary>
    /// <param name="environment">Reads an environment variable; null when unset.</param>
    public abstract bool HasSshAgent(Func<string, string?> environment);

    /// <summary>The .NET runtime, for example <c>.NET 10.0.5</c>.</summary>
    public static string Runtime => RuntimeInformation.FrameworkDescription;

    /// <summary>The operating system and the program's processor architecture.</summary>
    public static string Description =>
        $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})";

    /// <summary>
    /// Tells whether a text is a plain name of one file or folder: not a path, <c>..</c>, a device
    /// or a stream, and not changed by the system when it creates the file.
    /// </summary>
    /// <param name="name">The text.</param>
    public abstract bool IsFileName(string name);

    /// <summary>
    /// The sharing with which a writer keeps a second writer out while other programs read the
    /// file.
    /// </summary>
    public abstract FileShare SingleWriter { get; }

    /// <summary>
    /// The sharing with which a reader lets other programs write, and still finds a file held that
    /// <see cref="SingleWriter"/> keeps for one writer alone. On Windows a plain move over the open file
    /// fails with every sharing.
    /// </summary>
    public abstract FileShare Reader { get; }

    /// <summary>
    /// Opens an existing file, without a buffer: one would keep a part of a key file. A pipe, a socket or
    /// a device is refused at once, by what was opened and not by a look at the path before.
    /// </summary>
    /// <param name="path">The full path; a link is followed.</param>
    /// <param name="access">Reading, writing or both.</param>
    /// <param name="share">What others may do meanwhile.</param>
    /// <exception cref="NotAFileException">The path leads to something else.</exception>
    /// <exception cref="IOException">It is missing, held or cannot be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or it is a folder.</exception>
    public abstract FileStream OpenExisting(string path, FileAccess access, FileShare share);

    /// <summary>
    /// Tells whether a failure can come from a file that another program holds, so that another try can
    /// succeed. A missing file is never held, nor is a pipe or a device.
    /// </summary>
    /// <param name="failure">What the operation threw.</param>
    public abstract bool CanBeHeld(Exception failure);

    /// <summary>Whether an operation failed because there is no such file or folder.</summary>
    /// <param name="failure">What the operation threw.</param>
    public static bool IsMissing(Exception failure) =>
        failure is FileNotFoundException or DirectoryNotFoundException;

    /// <summary>The time a move or delete off the UI thread may wait for a held file.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Renames a file over the target. On Windows a file another program holds open cannot be
    /// moved or replaced, so the call tries again until the patience runs out.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="target">The target; an existing file is replaced.</param>
    /// <param name="patience">The longest wait; zero on the UI thread.</param>
    /// <exception cref="IOException">The file could not be moved.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or it is held.</exception>
    public abstract void MoveFile(string source, string target, TimeSpan patience);

    /// <summary>Deletes a file, waiting as <see cref="MoveFile"/> does; a missing one is fine.</summary>
    /// <param name="path">The file.</param>
    /// <param name="patience">The longest wait; zero on the UI thread.</param>
    /// <exception cref="IOException">The file could not be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or it is held.</exception>
    public abstract void DeleteFile(string path, TimeSpan patience);

    /// <summary>Tells whether a write failed for want of space on the drive or in a quota.</summary>
    /// <param name="failure">What the write threw.</param>
    public abstract bool IsDiskFull(Exception failure);

    /// <summary>Creates a missing folder, and its missing parents, for this account only.</summary>
    /// <param name="path">The folder; an existing one keeps its permissions.</param>
    public abstract void CreateOwnerOnlyFolder(string path);

    /// <summary>
    /// Takes the rights of everybody else from a folder that holds data of this program alone.
    /// </summary>
    /// <param name="path">An existing folder.</param>
    /// <exception cref="IOException">They could not be read or set.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract void MakeOwnerOnly(string path);

    /// <summary>
    /// On Windows, hides a file when the one it is about to replace is hidden. Its access list is its own.
    /// </summary>
    /// <param name="replaced">The old file; can be missing.</param>
    /// <param name="path">The new file, closed.</param>
    /// <exception cref="IOException">The mark could not be read or set.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public virtual void KeepHidden(string replaced, string path) { }

    /// <summary>
    /// Keeps the program running when it reaches the size the account allows for a file: the write fails
    /// instead. Linux and macOS end a program otherwise, with a copy of its memory on the drive. It lasts
    /// until the process ends, as the signal of the last write can arrive late.
    /// </summary>
    public virtual void SurviveSizeLimit() { }

    /// <summary>
    /// Keeps the memory of this process out of the files the system writes when a program crashes, as far as
    /// a program can ask for that. Call it before the first secret. On Linux and macOS, programs started from here
    /// inherit it, except those of <see cref="StartProgram"/>.
    /// </summary>
    /// <returns>Why the system refused, or null.</returns>
    public virtual string? KeepOutOfDumps() => null;

    /// <summary>
    /// Writes a text to standard error and ends the process, with an exit code that says failure. On Windows it ends
    /// before the system makes a report of its memory, so there is no entry in the event log either.
    /// </summary>
    /// <param name="text">What went wrong, without a text of a host or of the user.</param>
    public virtual void EndAfterError(string text) => Environment.FailFast(text);

    /// <summary>
    /// Loads a library that comes with the program before the system can load its own version of it, where the
    /// two would get mixed up. Call it before the toolkit starts.
    /// </summary>
    /// <param name="name">Its name without an extension.</param>
    /// <returns>Why it was not loaded, or null.</returns>
    public virtual string? LoadAhead(string name) => null;

    /// <summary>
    /// Takes every message bus that can be on another computer out of the environment. The toolkit and
    /// other libraries connect to what it names. Call it before the toolkit starts.
    /// </summary>
    /// <returns>The names of the variables that were changed.</returns>
    public virtual IReadOnlyList<string> RefuseRemoteBuses() => [];

    /// <summary>
    /// Makes a held key repeat. macOS offers accents for it otherwise, and a terminal gets the key once. Call it before
    /// the window toolkit starts. It lasts until the process ends.
    /// </summary>
    public virtual void RepeatHeldKeys() { }

    /// <summary>
    /// Opens a file. One it creates is for this account only; an existing one keeps its
    /// permissions. Every file of the program itself is created here.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How to open it; can be changed.</param>
    /// <exception cref="IOException">The file could not be opened or created.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract FileStream OpenOwnerOnly(string path, FileStreamOptions options);

    /// <summary>
    /// Requires that an open file is one. For a file opened in another way than by <see cref="OpenExisting"/>.
    /// </summary>
    /// <param name="file">The open file.</param>
    /// <exception cref="NotAFileException">It is a pipe, a socket or a device.</exception>
    public abstract void RequireRegularFile(FileStream file);

    /// <summary>Tells whether other accounts can read a file, from the rights of the open file.</summary>
    /// <param name="file">The open file.</param>
    /// <param name="path">Its path, which tells the file system.</param>
    /// <exception cref="IOException">The rights could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read them.</exception>
    public abstract OtherReaders ReadersOf(FileStream file, string path);

    /// <summary>
    /// Tells whether somebody else controls the content of a file that this account or the system's
    /// administrators should have written, from the rights of the open file.
    /// </summary>
    /// <param name="file">The open file.</param>
    /// <exception cref="IOException">The rights could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read them.</exception>
    public abstract OtherWriters WritersOf(FileStream file);

    /// <summary>
    /// Creates a file that will replace another or be new, for what the user saves. A new one gets the access
    /// its folder gives any new file. On Linux and macOS one that replaces a file has that file's permission bits
    /// from the start; on Windows it gets the folder's access too, and the old file's own list goes. The stream has
    /// no buffer.
    /// </summary>
    /// <param name="path">The file to create.</param>
    /// <param name="replaced">The file it will replace, in the same folder; can be missing.</param>
    /// <exception cref="IOException">The file could not be created.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract FileStream CreateWithFolderAccess(string path, string replaced);

    /// <summary>
    /// Tells whether a use of a path can make this computer contact another one, without such a use. True
    /// when the system does not say.
    /// </summary>
    /// <param name="path">A full path; it need not exist.</param>
    public abstract bool IsOnNetwork(string path);

    /// <summary>
    /// Tells whether the program can keep its files in a folder from other accounts. A drive that stores no
    /// access rights, such as a FAT one, gives all its files the same ones. True when the system does not say.
    /// </summary>
    /// <remarks>A folder on another computer is not asked, and counts as true.</remarks>
    /// <param name="folder">A full path; the folder need not exist.</param>
    public abstract bool StoresAccess(string folder);

    /// <summary>True where paths have backslashes, as on Windows.</summary>
    public virtual bool HasBackslashPaths => false;

    /// <summary>
    /// Finds a program, never in the current folder. Reads the file system. What it finds can change before a start.
    /// </summary>
    /// <param name="name">A plain name, or a full path.</param>
    /// <param name="folders">The value of <c>PATH</c>; null when unset. Relative folders in it do not count.</param>
    /// <param name="isBatch">
    /// True when the name leads to a script that <c>cmd.exe</c> runs, as on Windows: it parses the arguments again, so
    /// they are not safe there. The result is null then.
    /// </param>
    /// <returns>The full path, or null.</returns>
    public abstract string? FindProgram(string name, string? folders, out bool isBatch);

    /// <summary>The full paths a program can have, in the order to look.</summary>
    /// <param name="name">A plain name, or a full path.</param>
    /// <param name="folders">The value of <c>PATH</c>.</param>
    /// <param name="endings">What to add to a name that has none of them.</param>
    private protected IEnumerable<string> FindFile(
        string name,
        string? folders,
        params string[] endings
    )
    {
        string[] starts =
            !IsFileName(Path.GetFileName(name)) ? []
            : Path.IsPathFullyQualified(name) ? [name]
            : IsFileName(name)
                ?
                [
                    .. (folders ?? "")
                        .Split(Path.PathSeparator)
                        .Where(Path.IsPathFullyQualified)
                        .Select(folder => Path.GetFullPath(name, folder)),
                ]
            : [];
        return starts.SelectMany(start =>
            endings.Contains(Path.GetExtension(start), StringComparer.OrdinalIgnoreCase)
                ? [start]
                : endings.Select(ending => start + ending)
        );
    }

    /// <summary>
    /// Starts a program without a shell and without a terminal. It gets no handle of this program but its three pipes.
    /// </summary>
    /// <param name="start">What to start.</param>
    /// <exception cref="IOException">The system does not start it.</exception>
    public abstract LocalProgram StartProgram(ProgramStart start);

    private static OsTraits Detect()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsTraits();
        }
        return OperatingSystem.IsMacOS() ? new MacTraits() : new LinuxTraits();
    }
}
