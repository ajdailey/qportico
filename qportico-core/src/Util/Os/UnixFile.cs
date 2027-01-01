using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using QPortico.Core.IO;

namespace QPortico.Core.Util.Os;

/// <summary>What the system says about an open file.</summary>
/// <param name="Mode">Its kind and mode.</param>
/// <param name="IsNullDevice">
/// Whether a device is the null device, by its number, which is the same on every Linux and every macOS.
/// </param>
/// <param name="Owner">The number of the account it belongs to.</param>
/// <param name="Group">The number of its group.</param>
/// <param name="Device">The number of the drive it is on.</param>
internal readonly record struct UnixStatus(
    int Mode,
    bool IsNullDevice,
    uint Owner,
    uint Group,
    long Device
);

/// <summary>
/// What .NET cannot do with a file on Linux and macOS: open it without waiting for the other end of a
/// pipe, and tell what it has opened.
/// </summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Only the traits of Linux and macOS create these classes."
)]
internal abstract class UnixFile
{
    private const int _kindBits = 0xF000;
    private const int _device = 0x2000;
    private const int _folder = 0x4000;
    private const int _regular = 0x8000;

    private const int _writeOnly = 1;
    private const int _readWrite = 2;

    private const int _shared = 1;
    private const int _exclusive = 2;
    private const int _withoutWaiting = 4;
    private const int _unlock = 8;

    /// <summary>The system's numbers for no waiting, no terminal and no inheritance.</summary>
    private protected abstract int OpenFlags { get; }

    /// <summary>The number to open the name only, which needs no right to read.</summary>
    private protected abstract int NameOnly { get; }

    /// <summary>
    /// Opens a file or folder, the only way here: without the numbers above, the open of a pipe waits for
    /// its other end. The receiver disposes the handle.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="access">Further numbers; none for reading.</param>
    private protected SafeFileHandle OpenHandle(string path, int access = 0)
    {
        var name = UnixCalls.Name(path);
        int number;
        while ((number = UnixCalls.OpenFile(name, OpenFlags | access)) < 0)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != UnixCalls.Interrupted)
            {
                throw UnixCalls.Failure(error);
            }
        }
        return new SafeFileHandle(number, ownsHandle: true);
    }

    /// <summary>Asks about an open file; null after a failure.</summary>
    private protected abstract UnixStatus? StatusOf(int number);

    /// <summary>Requires that the system finds a path, which needs no right to read what is there.</summary>
    /// <exception cref="IOException">Nothing is there, or the system does not tell.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not look into a folder on the way.</exception>
    internal void RequireThere(string path) => OpenHandle(path, NameOnly).Dispose();

    /// <summary>Opens an existing file as <see cref="OsTraits.OpenExisting"/> says.</summary>
    internal FileStream Open(string path, FileAccess access, FileShare share)
    {
#pragma warning disable CA2000 // The stream owns the handle; a failure disposes it below.
        var handle = OpenHandle(
            path,
            access switch
            {
                FileAccess.Read => 0,
                FileAccess.Write => _writeOnly,
                _ => _readWrite,
            }
        );
#pragma warning restore CA2000
        try
        {
            RequireFile(handle);
            Lock(UnixCalls.Number(handle), share);
            return new LockedFile(handle, access, Unlock);
        }
        catch
        {
            Unlock(handle);
            handle.Dispose();
            throw;
        }
    }

    /// <exception cref="NotAFileException">The open file is a pipe, a socket or a device.</exception>
    /// <exception cref="UnauthorizedAccessException">It is a folder.</exception>
    internal void RequireFile(SafeFileHandle handle)
    {
        var status = Status(handle);
        var kind = status.Mode & _kindBits;
        if (kind == _folder)
        {
            throw UnixCalls.Failure(UnixCalls.IsFolder);
        }
        if (kind != _regular)
        {
            throw new NotAFileException(kind == _device && status.IsNullDevice);
        }
    }

    /// <summary>What the system says about an open file.</summary>
    /// <exception cref="IOException">It does not say.</exception>
    internal UnixStatus Status(SafeFileHandle handle) =>
        StatusOf(UnixCalls.Number(handle)) ?? throw UnixCalls.Failure();

    /// <summary>What the system says about what has a path, without a right to read it.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    internal UnixStatus StatusOf(string path)
    {
        using var handle = OpenHandle(path, NameOnly);
        return Status(handle);
    }

    /// <summary>Whether an open file has an access list that names more accounts; one of macOS does not show.</summary>
    /// <exception cref="IOException">The system does not say.</exception>
    internal virtual bool HasAccessList(SafeFileHandle handle) => false;

    /// <summary>The advisory lock .NET takes for the same sharing; its other files honor it.</summary>
    private static void Lock(int number, FileShare share)
    {
        var kind = share == FileShare.None ? _exclusive : _shared;
        // Another failure is that of a drive without locks.
        if (
            UnixCalls.LockFile(number, kind | _withoutWaiting) < 0
            && Marshal.GetLastPInvokeError()
                is var error
                    and (UnixCalls.LinuxHeld or UnixCalls.MacHeld)
        )
        {
            throw new IOException("Another program holds the file.", error);
        }
    }

    /// <summary>Takes back the lock; a failure leaves it to the close.</summary>
    private static void Unlock(SafeFileHandle handle)
    {
        var isKept = false;
        try
        {
            // Another thread could close it now, and the number would then be that of another file.
            handle.DangerousAddRef(ref isKept);
            _ = UnixCalls.LockFile(UnixCalls.Number(handle), _unlock);
        }
        catch (ObjectDisposedException)
        {
            // The close took back the lock.
        }
        finally
        {
            if (isKept)
            {
                handle.DangerousRelease();
            }
        }
    }
}
