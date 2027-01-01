using System.Text;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;

namespace QPortico.Core.Ssh.Config;

/// <summary>
/// Reads configuration files from the drive. The owner and the rights are asked of the open file, so what
/// was checked is what was read. One object serves one reading.
/// </summary>
/// <param name="os">Opens the files.</param>
public sealed class ConfigFiles(OsTraits os) : IConfigFiles
{
    /// <summary>The most bytes of one file.</summary>
    public const int Longest = 1_024 * 1_024;

    /// <summary>The most names looked at for patterns, for all of them together.</summary>
    public const int MostNames = 10_000;

    private int _names;

    /// <inheritdoc/>
    public async Task<string?> ReadAsync(string path, CancellationToken cancel)
    {
        try
        {
            return await new SteadyFile(path, Longest, os)
                .UseAsync(
                    () => os.OpenExisting(path, FileAccess.Read, os.Reader),
                    (file, content) =>
                    {
                        Check(path, os.WritersOf(file));
                        return Task.FromResult<string?>(
                            Encoding.UTF8.GetString(content.Memory.Span)
                        );
                    },
                    cancel
                )
                .ConfigureAwait(false);
        }
        catch (NotAFileException e) when (e.IsNullDevice)
        {
            // Some people put it there so that a file says nothing.
            return null;
        }
        catch (IOException e) when (OsTraits.IsMissing(e))
        {
            // Without a file nothing is stated, as in OpenSSH.
            return null;
        }
        catch (UnauthorizedAccessException) when (Directory.Exists(path))
        {
            // OpenSSH takes a folder as an empty file.
            return null;
        }
        catch (InvalidDataException e)
        {
            throw new ConfigException(ConfigProblem.TooMuch, path, 0, "it is too long", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ConfigException(
                ConfigProblem.Unreadable,
                path,
                0,
                $"it cannot be read: {e.Message}",
                e
            );
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Find(string pattern, CancellationToken cancel)
    {
        var path = IncludePattern.Parse(pattern)
            ?? throw new ConfigException(
                ConfigProblem.Damaged,
                pattern,
                0,
                "the pattern is not supported"
            );
        List<string> found = [path.Root];
        foreach (var part in path.Parts)
        {
            // The user wrote the path, so a part can be a link to elsewhere. The caller resolved every "..".
            found = part.IsPattern
                ? [.. found.SelectMany(folder => Names(folder, part, pattern, cancel))]
                : [.. found.Select(folder => Path.GetFullPath(part.Text, folder))];
        }
        return found;
    }

    /// <summary>The names in a folder that a pattern takes, in the order of their characters.</summary>
    private List<string> Names(
        string folder,
        IncludeName part,
        string pattern,
        CancellationToken cancel
    )
    {
        List<string> names = [];
        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                cancel.ThrowIfCancellationRequested();
                if (++_names > MostNames)
                {
                    throw new ConfigException(
                        ConfigProblem.TooMuch,
                        pattern,
                        0,
                        "there are too many files to look through for an include"
                    );
                }
                if (part.Matches(Path.GetFileName(path)))
                {
                    names.Add(path);
                }
            }
        }
        catch (IOException e) when (OsTraits.IsMissing(e) || File.Exists(folder))
        {
            // No such folder, so the pattern names nothing.
            return [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A folder nobody may look into can hide the line with the jump host.
            throw new ConfigException(
                ConfigProblem.Unreadable,
                folder,
                0,
                $"its names cannot be read: {e.Message}",
                e
            );
        }
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    private static void Check(string path, OtherWriters writers)
    {
        if (writers == OtherWriters.ForeignOwner)
        {
            throw new ConfigException(
                ConfigProblem.ForeignOwner,
                path,
                0,
                "it belongs to another account"
            );
        }
        if (writers == OtherWriters.Some)
        {
            throw new ConfigException(
                ConfigProblem.OtherWriters,
                path,
                0,
                "other accounts may write it"
            );
        }
    }
}
