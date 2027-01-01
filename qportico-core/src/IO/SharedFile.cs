using System.Diagnostics;
using System.Security.Cryptography;
using QPortico.Core.Util.Os;

namespace QPortico.Core.IO;

/// <summary>
/// A file that several running copies of a program change. A change takes a lock, reads the file again, and
/// replaces it as a whole, so that no copy writes back what another one removed.
/// </summary>
/// <remarks>The lock keeps out only programs that take it: an editor can still write at any moment.</remarks>
/// <param name="path">The full path of the file.</param>
/// <param name="lockPath">
/// The full path of the lock file, which several files can have in common. It stays empty. Nobody may delete it: a
/// copy that creates a new one would not notice who holds the old one.
/// </param>
/// <param name="longest">The most bytes the file can have.</param>
/// <param name="os">Opens, creates and replaces the files.</param>
/// <param name="patience">The longest wait for the lock or a held file; null for <see cref="OsTraits.Patience"/>.</param>
public sealed class SharedFile(
    string path,
    string lockPath,
    int longest,
    OsTraits os,
    TimeSpan? patience = null
)
{
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(10);

    private readonly TimeSpan _patience = patience ?? OsTraits.Patience;

    /// <summary>Reads the file without the lock, in one try. A writer replaces it whole, so it is never half of one.</summary>
    /// <returns>Null when there is no file.</returns>
    /// <exception cref="InvalidDataException">It is too long.</exception>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">It cannot be read.</exception>
    public SharedContent? Read()
    {
        FileStream file;
        try
        {
            file = os.OpenExisting(path, FileAccess.Read, os.Reader);
        }
        catch (Exception e) when (OsTraits.IsMissing(e))
        {
            // The caller gets to know that there is no file.
            return null;
        }
        using (file)
        {
            var (writers, doubt) = WritersOf(file);
            // One byte more than the file says, so a device or a growing file ends the read too.
            var bytes = new byte[Math.Min(file.Length, longest) + 1];
            var length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return length < bytes.Length
                ? new SharedContent(bytes.AsMemory(0, length), writers, doubt)
                : throw new InvalidDataException("the file is too long or changes during the read");
        }
    }

    /// <summary>Holds the lock while a change runs. Creates the folder when it is missing.</summary>
    /// <param name="change">Reads and writes through what it gets, and not after its end.</param>
    /// <param name="cancel">Ends the wait for the lock.</param>
    /// <returns>What the change returns.</returns>
    /// <exception cref="IOException">The lock was not free in time, or cannot be taken.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    public async Task<T> HoldAsync<T>(Func<HeldFile, Task<T>> change, CancellationToken cancel)
    {
        os.CreateOwnerOnlyFolder(Path.GetDirectoryName(lockPath)!);
        var held = await RetryAsync(Lock, cancel).ConfigureAwait(false);
        await using var _ = held.ConfigureAwait(false);
        return await change(new HeldFile(this, cancel)).ConfigureAwait(false);
    }

    private FileStream Lock() =>
        os.OpenOwnerOnly(
            lockPath,
            new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                BufferSize = 0,
            }
        );

    private async Task<T> RetryAsync<T>(Func<T> operation, CancellationToken cancel)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                return operation();
            }
            catch (Exception e)
                when (os.CanBeHeld(e) && Stopwatch.GetElapsedTime(start) < _patience)
            {
                // Held; the next try follows.
            }
            await Task.Delay(_pause, cancel).ConfigureAwait(false);
        }
    }

    private (OtherWriters? Writers, string? Doubt) WritersOf(FileStream file)
    {
        try
        {
            return (os.WritersOf(file), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, e.Message);
        }
    }

    /// <summary>The file while the lock is held.</summary>
    public sealed class HeldFile
    {
        private readonly SharedFile _file;
        private readonly CancellationToken _cancel;

        internal HeldFile(SharedFile file, CancellationToken cancel) =>
            (_file, _cancel) = (file, cancel);

        /// <summary>Reads the file, and waits for a program that holds it, such as an editor.</summary>
        /// <inheritdoc cref="SharedFile.Read" path="/returns|/exception"/>
        public Task<SharedContent?> ReadAsync() => _file.RetryAsync(_file.Read, _cancel);

        /// <summary>Replaces the file by one that only the user's account may read.</summary>
        /// <param name="text">The new content, written as UTF-8.</param>
        /// <exception cref="IOException">It cannot be written; the old content stays.</exception>
        /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
        public void Write(string text) => AtomicFile.Write(_file.Target, text, _file.Seam);

        /// <summary>Deletes the file; a missing one is fine.</summary>
        /// <exception cref="IOException">It cannot be deleted.</exception>
        /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
        public void Delete() => _file.Seam.DeleteFile(_file.Target, OsTraits.Patience);

        /// <summary>
        /// Renames the file to <c>name.time-random.invalid</c>, with the time in UTC. The random part keeps an earlier copy of
        /// the same second.
        /// </summary>
        /// <returns>The new path, or null when there is no file.</returns>
        /// <exception cref="IOException">It cannot be renamed.</exception>
        /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
        public string? SetAside()
        {
            var aside =
                $"{_file.Target}.{DateTime.UtcNow:yyyyMMdd'T'HHmmss'Z'}-{RandomNumberGenerator.GetHexString(8, lowercase: true)}.invalid";
            try
            {
                _file.Seam.MoveFile(_file.Target, aside, OsTraits.Patience);
                return aside;
            }
            catch (Exception e) when (OsTraits.IsMissing(e))
            {
                // The caller gets to know that there is no file.
                return null;
            }
        }
    }

    private string Target => path;

    private OsTraits Seam => os;
}
