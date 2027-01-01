using System.Text;
using QPortico.Core.IO;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>What a known-hosts file says about a host.</summary>
/// <param name="Path">The file.</param>
/// <param name="Lines">The lines about the host.</param>
/// <param name="HasHashed">Whether a line of any host hides its name.</param>
internal sealed record KnownHostsContent(
    string Path,
    IReadOnlyList<KnownHostsLine> Lines,
    bool HasHashed
)
{
    /// <summary>The lines that were left out although they could be about the host, the first ones.</summary>
    internal IReadOnlyList<string> Problems { get; init; } = [];

    /// <summary>
    /// The first line with a marker we do not know, or that revokes a key of a type we do not know. The user has to
    /// know that it has no effect.
    /// </summary>
    internal (int Line, bool HasUnknownMarker)? Ignored { get; init; }

    /// <summary>How many more there are.</summary>
    internal int MoreProblems { get; init; }
}

/// <summary>
/// A known-hosts file, which other programs use too. It is only ever appended to, so nothing they
/// wrote is lost and a symbolic link stays one.
/// </summary>
/// <param name="path">The full path.</param>
/// <param name="name">The host the caller wants to know about.</param>
/// <param name="os">Opens and creates the file.</param>
internal sealed class KnownHostsFile(string path, KnownHostsName name, OsTraits os)
{
    /// <summary>The most bytes of a file.</summary>
    internal const int Longest = 16 * 1_024 * 1_024;

    internal string Path => path;

    /// <summary>The most lines about one host. Every one is compared with the key it shows.</summary>
    internal const int MostLines = 10_000;

    /// <summary>The most lines that the log names.</summary>
    internal const int MostProblems = 10;

    /// <summary>Held while a login of this program appends.</summary>
    private static readonly SemaphoreSlim _appending = new(1);

    private readonly SteadyFile _file = new(path, Longest, os);

    /// <summary>Whether the path led to the null device when it was read last.</summary>
    private bool _isNull;

    /// <summary>
    /// Reads the file. A missing one says nothing, nor does the null device, which some people put there so
    /// that no host is remembered.
    /// </summary>
    /// <exception cref="SshException">
    /// It exists and cannot be read, or is too long, so it could say that the key is revoked.
    /// </exception>
    internal async Task<KnownHostsContent> ReadAsync(CancellationToken cancel)
    {
        _isNull = false;
        try
        {
            using var content = await _file.ReadAsync(cancel).ConfigureAwait(false);
            return Parse(content.Memory.Span, cancel);
        }
        catch (NotAFileException e) when (e.IsNullDevice)
        {
            _isNull = true;
            return new KnownHostsContent(path, [], HasHashed: false);
        }
        catch (IOException e) when (IsMissing(e))
        {
            return new KnownHostsContent(path, [], HasHashed: false);
        }
        catch (Exception e)
            when (e is UnauthorizedAccessException or (IOException and not SshException))
        {
            throw Unreadable($"cannot be read: {e.Message}", e);
        }
        catch (InvalidDataException e)
        {
            throw Unreadable($"cannot be read: {e.Message}", e);
        }
    }

    /// <summary>
    /// Appends a line. The file, and its folder, are made for this account only when they are missing.
    /// </summary>
    /// <param name="choose">
    /// Gets what the file says now, while no other login can append, and returns the line without its
    /// end, or null to leave the file as it is.
    /// </param>
    /// <param name="cancel">Ends the wait for the file, and nothing once the line is being written.</param>
    /// <exception cref="SshException">As for <see cref="ReadAsync(CancellationToken)"/>.</exception>
    /// <exception cref="IOException">The line could not be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    internal async Task AppendAsync(
        Func<KnownHostsContent, string?> choose,
        CancellationToken cancel
    )
    {
        if (_isNull)
        {
            throw new IOException("It is the null device, which keeps nothing.");
        }
        await _appending.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            os.CreateOwnerOnlyFolder(System.IO.Path.GetDirectoryName(path)!);
            // On Linux and macOS other programs do not notice our lock, so the content must rest too.
            await _file
                .UseAsync(
                    OpenToAppend,
                    async (stream, content) =>
                    {
                        if (choose(Parse(content.Memory.Span, cancel)) is { } line)
                        {
                            await WriteAsync(stream, Encoding.UTF8.GetBytes(line + "\n"))
                                .ConfigureAwait(false);
                        }
                        return true;
                    },
                    cancel
                )
                .ConfigureAwait(false);
        }
        catch (InvalidDataException e)
        {
            throw Unreadable($"cannot be read: {e.Message}", e);
        }
        finally
        {
            _appending.Release();
        }
    }

    internal SshException Unreadable(string reason, Exception? cause = null) =>
        new(SshFailure.KnownHostsUnreadable, $"The known-hosts file {path} {reason}", cause)
        {
            FilePath = path,
        };

    /// <summary>Unbuffered, so that a line goes out in one call.</summary>
    private FileStream OpenToAppend()
    {
        var file = os.OpenOwnerOnly(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = os.SingleWriter,
                BufferSize = 0,
            }
        );
        try
        {
            os.RequireRegularFile(file);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private KnownHostsContent Parse(ReadOnlySpan<byte> text, CancellationToken cancel)
    {
        // Windows PowerShell writes UTF-16 by default. Every line in it would look damaged.
        if (text is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
        {
            throw Unreadable("is UTF-16 and not UTF-8.");
        }
        // Text that an old shell has appended as UTF-16 can be a revocation.
        if (text.Contains((byte)0))
        {
            throw Unreadable("has a zero byte, as text in UTF-16 has.");
        }
        if (text.StartsWith("\uFEFF"u8))
        {
            text = text["\uFEFF"u8.Length..];
        }
        var lines = new List<KnownHostsLine>();
        var problems = new List<string>();
        var moreProblems = 0;
        (int, bool)? ignored = null;
        var hasHashed = false;
        var steps = 0L;
        for (var number = 1; !text.IsEmpty; number++)
        {
            cancel.ThrowIfCancellationRequested();
            var end = text.IndexOf((byte)'\n');
            var line = end < 0 ? text : text[..end];
            text = end < 0 ? [] : text[(end + 1)..];
            var read = KnownHostsLine.Read(line, name, ref steps, out var hashed, out var problem);
            if (read is not null)
            {
                lines.Add(read with { Number = number });
                if (lines.Count > MostLines)
                {
                    throw Unreadable($"has more than {MostLines} lines about this host.");
                }
            }
            if (problem is LineProblem.UnknownMarker or LineProblem.UnknownKeyType)
            {
                ignored ??= (number, problem == LineProblem.UnknownMarker);
            }
            if (problem is { } why && problems.Count < MostProblems)
            {
                problems.Add($"Line {number} {Explain(why)}, so it does nothing");
            }
            else if (problem is not null)
            {
                moreProblems++;
            }
            hasHashed |= hashed;
            if (steps > HostPattern.MostSteps)
            {
                throw Unreadable("has patterns that take too long to compare.");
            }
        }
        return new KnownHostsContent(path, lines, hasHashed)
        {
            Problems = problems,
            Ignored = ignored,
            MoreProblems = moreProblems,
        };
    }

    private static string Explain(LineProblem problem) =>
        problem switch
        {
            LineProblem.UnknownMarker => "has an unknown marker",
            LineProblem.UnknownKeyType => "revokes a key of an unknown type",
            _ => "has a name that cannot be read",
        };

    /// <summary>
    /// Writes a line behind the last one and reads it back. The system's append mode is not in use, so
    /// a program that writes at the same moment can damage the line; it is then written once more.
    /// </summary>
    private static async Task WriteAsync(FileStream stream, byte[] line)
    {
        for (var tries = 1; tries <= 2; tries++)
        {
            var start = stream.Seek(0, SeekOrigin.End);
            byte[] bytes = await EndsLineAsync(stream).ConfigureAwait(false)
                ? line
                : [(byte)'\n', .. line];
            if (start + bytes.Length > Longest)
            {
                throw new IOException("The file would get too long to be read again.");
            }
            stream.Seek(start, SeekOrigin.Begin);
            await stream.WriteAsync(bytes).ConfigureAwait(false);
            stream.Flush(flushToDisk: true);
            stream.Seek(start, SeekOrigin.Begin);
            var written = new byte[bytes.Length];
            var count = await stream
                .ReadAtLeastAsync(written, written.Length, throwOnEndOfStream: false)
                .ConfigureAwait(false);
            if (count == written.Length && written.AsSpan().SequenceEqual(bytes))
            {
                return;
            }
        }
        throw new IOException("Another program writes to the file.");
    }

    private static async Task<bool> EndsLineAsync(FileStream stream)
    {
        if (stream.Length == 0)
        {
            return true;
        }
        stream.Seek(-1, SeekOrigin.End);
        var last = new byte[1];
        await stream.ReadExactlyAsync(last).ConfigureAwait(false);
        return last[0] == '\n';
    }

    /// <summary>
    /// Whether the failure means that there is no such file. A path below a file leads nowhere too,
    /// which Linux and macOS report as a general failure.
    /// </summary>
    private bool IsMissing(IOException failure)
    {
        if (OsTraits.IsMissing(failure))
        {
            return true;
        }
        var parent = System.IO.Path.GetDirectoryName(path);
        while (failure is not SshException && parent is not null)
        {
            if (File.Exists(parent))
            {
                return true;
            }
            parent = System.IO.Path.GetDirectoryName(parent);
        }
        return false;
    }
}
