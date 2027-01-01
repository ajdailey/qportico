using QPortico.Core.IO;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// A user certificate: the one beside a key file, under the name <c>ssh-keygen -s</c> gives it, or one the user
/// names. The host judges it; here only what makes it useless for a login is checked. The caller compares its key
/// with the file's.
/// </summary>
internal static class CertificateFile
{
    /// <summary>The most bytes of the file.</summary>
    internal const int Longest = 48 * 1_024;

    internal static string PathFor(string keyPath) => keyPath + "-cert.pub";

    /// <summary>Reads the file beside a key file.</summary>
    /// <param name="keyPath">The key file.</param>
    /// <param name="now">The time.</param>
    /// <param name="os">Opens the file.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <returns>The certificate, or null and the reason; there is no reason for a missing file.</returns>
    internal static Task<(Certificate? Certificate, string? Reason)> ReadBesideAsync(
        string keyPath,
        DateTimeOffset now,
        OsTraits os,
        CancellationToken cancel
    ) => ReadAsync(PathFor(keyPath), now, os, cancel);

    /// <summary>Reads a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="now">What its validity is compared with.</param>
    /// <param name="os">Opens the file.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <returns>The certificate, or null and the reason; there is no reason for a missing file.</returns>
    internal static async Task<(Certificate? Certificate, string? Reason)> ReadAsync(
        string path,
        DateTimeOffset now,
        OsTraits os,
        CancellationToken cancel
    )
    {
        try
        {
            using var content = await new SteadyFile(path, Longest, os)
                .ReadAsync(cancel)
                .ConfigureAwait(false);
            var certificate = Parse(content.Memory.Span);
            certificate.RequireUser(now);
            return (certificate, null);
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

    /// <summary>Reads one line: the type, the certificate in Base64, and a comment.</summary>
    /// <exception cref="InvalidDataException">It is something else.</exception>
    /// <exception cref="ProtocolException">It is damaged or of a type we do not use.</exception>
    internal static Certificate Parse(ReadOnlySpan<byte> content)
    {
        var (type, blob) = PublicKeyFile.ReadLine(content);
        var certificate = Certificate.Parse(blob.Span);
        return type == Certificate.NameFor(certificate.KeyType)
            ? certificate
            : throw new InvalidDataException("It names another type than its certificate has.");
    }
}
