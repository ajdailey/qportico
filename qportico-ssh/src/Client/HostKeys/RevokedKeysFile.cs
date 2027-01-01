using QPortico.Core.IO;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>
/// A text file with one public key a line, none of which may be accepted. Whatever cannot be understood ends the
/// attempt, as in OpenSSH: it could mean the key the host shows.
/// </summary>
/// <param name="path">The full path.</param>
/// <param name="os">Opens the file.</param>
internal sealed class RevokedKeysFile(string path, OsTraits os)
{
    internal const int MostKeys = 100_000;

    /// <summary>What a key revocation list of OpenSSH starts with. We do not read those.</summary>
    private static ReadOnlySpan<byte> _listMark => "SSHKRL\n\0"u8;

    /// <summary>Reads the file. The null device revokes nothing.</summary>
    /// <returns>Its keys as lines that hold for every host.</returns>
    /// <exception cref="SshException">It is missing, cannot be read, or has something else in it.</exception>
    internal async Task<KnownHostsContent> ReadAsync(CancellationToken cancel)
    {
        try
        {
            using var content = await new SteadyFile(path, KnownHostsFile.Longest, os)
                .ReadAsync(cancel)
                .ConfigureAwait(false);
            return new KnownHostsContent(
                path,
                Parse(content.Memory.Span, cancel),
                HasHashed: false
            );
        }
        catch (NotAFileException e) when (e.IsNullDevice)
        {
            return new KnownHostsContent(path, [], HasHashed: false);
        }
        catch (Exception e)
            when (e
                    is UnauthorizedAccessException
                        or InvalidDataException
                        or (IOException and not SshException)
            )
        {
            throw Unreadable($"cannot be read: {e.Message}", e);
        }
    }

    private List<KnownHostsLine> Parse(ReadOnlySpan<byte> text, CancellationToken cancel)
    {
        if (text.StartsWith(_listMark))
        {
            throw Unreadable("is a binary key revocation list, which is not supported.");
        }
        if (text.StartsWith("\uFEFF"u8))
        {
            text = text["\uFEFF"u8.Length..];
        }
        List<KnownHostsLine> lines = [];
        for (var number = 1; !text.IsEmpty; number++)
        {
            cancel.ThrowIfCancellationRequested();
            var end = text.IndexOf((byte)'\n');
            var line = (end < 0 ? text : text[..end]).Trim(" \t\r"u8);
            text = end < 0 ? [] : text[(end + 1)..];
            if (line.IsEmpty || line[0] == '#')
            {
                continue;
            }
            // One of an unknown type can be a typing error.
            if (Read(line) is not { IsOfKnownType: true } key)
            {
                throw Unreadable($"has no public key in line {number}.");
            }
            if (lines.Count == MostKeys)
            {
                throw Unreadable($"has more than {MostKeys} keys.");
            }
            lines.Add(
                new KnownHostsLine(LineKind.Revoked, key, EveryHost: true) { Number = number }
            );
        }
        return lines;
    }

    private static KnownKey? Read(ReadOnlySpan<byte> line)
    {
        var blank = line.IndexOfAny((byte)' ', (byte)'\t');
        if (blank < 0)
        {
            return null;
        }
        var key = line[blank..].TrimStart(" \t"u8);
        var end = key.IndexOfAny((byte)' ', (byte)'\t');
        return KnownKey.ReadRevoked(line[..blank], end < 0 ? key : key[..end]);
    }

    private SshException Unreadable(string reason, Exception? cause = null) =>
        new(SshFailure.RevokedKeysUnreadable, $"The file of revoked keys {path} {reason}", cause)
        {
            FilePath = path,
        };
}
