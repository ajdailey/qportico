using System.Security.Cryptography;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// The public keys of the files the user names, to choose among the keys of an agent. Nobody is asked for a
/// passphrase. A file whose key does not show is left out with a line in the log, so an agent offers less, never
/// more.
/// </summary>
/// <param name="paths">The files: private keys, or their public ones.</param>
/// <param name="certificates">The keys of these count too.</param>
/// <param name="os">Opens the files.</param>
/// <param name="timer">The login's clock.</param>
/// <param name="log">Learns which files do not count.</param>
internal sealed class NamedKeys(
    IReadOnlyList<string> paths,
    NamedCertificates certificates,
    OsTraits os,
    LoginTimer timer,
    IClientLog log
)
{
    private HashSet<string>? _pairs;

    /// <summary>Returns the keys as <see cref="OutsideKey.Pair"/> has them.</summary>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    internal async Task<IReadOnlySet<string>> PairsAsync()
    {
        if (_pairs is not null)
        {
            return _pairs;
        }
        HashSet<string> pairs =
        [
            .. (await certificates.AllAsync().ConfigureAwait(false)).Select(each =>
                Convert.ToBase64String(each.KeyBlob.Span)
            ),
        ];
        foreach (var path in paths)
        {
            var pair = await TryAsync(PublicKeyFile.PathFor(path), ReadPublicAsync)
                .ConfigureAwait(false)
                ?? await TryAsync(path, ReadAnyAsync).ConfigureAwait(false);
            if (pair is null)
            {
                log.Information($"No key of an agent is known to be that of {ShownText.Of(path)}");
                continue;
            }
            pairs.Add(pair);
        }
        return _pairs = pairs;
    }

    /// <summary>Reads a private or a public key. No text of a private one stays in memory.</summary>
    private async Task<string?> ReadAnyAsync(string path)
    {
        if (await IsPublicAsync(path).ConfigureAwait(false))
        {
            return await ReadPublicAsync(path).ConfigureAwait(false);
        }
        using var text = await KeyText.ReadAsync(path, os, timer.Token).ConfigureAwait(false);
        var (open, locked) = KeyReader.Read(text);
        using (open)
        {
            return (open?.PublicKey ?? locked?.PublicKey) is { } key
                ? Convert.ToBase64String(key.Blob.Span)
                : null;
        }
    }

    private async Task<bool> IsPublicAsync(string path)
    {
        using var content = await new SteadyFile(path, KeyText.LargestFile, os)
            .ReadAsync(timer.Token)
            .ConfigureAwait(false);
        var text = content.Memory.Span.TrimStart(" \t"u8);
        return text.StartsWith("ssh-"u8) || text.StartsWith("ecdsa-"u8) || text.StartsWith("sk-"u8);
    }

    private async Task<string?> ReadPublicAsync(string path)
    {
        using var content = await new SteadyFile(path, PublicKeyFile.Longest, os)
            .ReadAsync(timer.Token)
            .ConfigureAwait(false);
        var (_, blob) = PublicKeyFile.ReadLine(content.Memory.Span);
        return OutsideKey.Read(blob, timer.Now).Pair;
    }

    private async Task<string?> TryAsync(string path, Func<string, Task<string?>> read)
    {
        try
        {
            return await read(path).ConfigureAwait(false);
        }
        catch (IOException e) when (OsTraits.IsMissing(e))
        {
            // The usual case for a public key, and the caller logs that nothing was found.
            return null;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or InvalidDataException
                        or NotSupportedException
                        or ProtocolException
                        or CryptographicException
            )
        {
            log.Information($"Not used: {ShownText.Of(path)}. {ShownText.Of(e.Message)}");
            return null;
        }
    }
}
