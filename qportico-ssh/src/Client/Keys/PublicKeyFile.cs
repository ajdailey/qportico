using System.Text;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// The <c>.pub</c> file beside a key file that does not show its public key. With it the host is asked
/// before the user. Nothing vouches for the file: its key counts only once the unlocked one is the
/// same.
/// </summary>
internal static class PublicKeyFile
{
    /// <summary>The most bytes of the file.</summary>
    internal const int Longest = 16 * 1_024;

    internal static string PathFor(string keyPath) => keyPath + ".pub";

    /// <summary>Reads the file beside a key file.</summary>
    /// <param name="keyPath">The key file.</param>
    /// <param name="locked">What it holds.</param>
    /// <param name="os">Opens the file.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <returns>The key, or null and the reason; there is no reason for a missing file.</returns>
    internal static async Task<(PublicKey? Key, string? Reason)> ReadAsync(
        string keyPath,
        LockedKey locked,
        OsTraits os,
        CancellationToken cancel
    )
    {
        var path = PathFor(keyPath);
        try
        {
            using var content = await new SteadyFile(path, Longest, os)
                .ReadAsync(cancel)
                .ConfigureAwait(false);
            var key = Parse(content.Memory.Span);
            return locked.CanBe(key) ? (key, null) : (null, "It has a key of another type.");
        }
        catch (IOException e) when (OsTraits.IsMissing(e))
        {
            // The usual case.
            return (null, null);
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or ProtocolException
            )
        {
            return (null, e.Message);
        }
    }

    /// <summary>Reads one line: the type, the key in Base64, and a comment.</summary>
    /// <exception cref="InvalidDataException">It is something else.</exception>
    /// <exception cref="ProtocolException">The key is damaged or of a type we do not use.</exception>
    internal static PublicKey Parse(ReadOnlySpan<byte> content)
    {
        var (type, blob) = ReadLine(content);
        var key = PublicKey.Parse(blob.Span);
        return key.Type == type
            ? key
            : throw new InvalidDataException("It names another type than its key has.");
    }

    /// <summary>Splits one line into the type it names and the bytes behind it.</summary>
    /// <exception cref="InvalidDataException">It is something else.</exception>
    internal static (string Type, ReadOnlyMemory<byte> Blob) ReadLine(ReadOnlySpan<byte> content)
    {
        var line = Encoding.UTF8.GetString(content).Trim();
        var parts = line.Split((char[])[' ', '\t'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || line.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new InvalidDataException("It is not one line with a public key.");
        }
        var blob = new byte[parts[1].Length];
        return Convert.TryFromBase64String(parts[1], blob, out var length)
            ? (parts[0], blob.AsMemory(0, length))
            : throw new InvalidDataException("Its text is damaged.");
    }
}
