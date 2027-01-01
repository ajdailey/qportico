using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// The user certificates that the target names. One login reads each file once, when a key first asks for its
/// certificates. One that cannot be used is skipped with a line in the log.
/// </summary>
/// <param name="paths">The files.</param>
/// <param name="os">Opens them.</param>
/// <param name="timer">The login's clock.</param>
/// <param name="log">Learns what is used and why another is not.</param>
internal sealed class NamedCertificates(
    IReadOnlyList<string> paths,
    OsTraits os,
    LoginTimer timer,
    IClientLog log
)
{
    private List<Certificate>? _all;

    /// <summary>Returns the certificates for a public key, in the order of the files.</summary>
    /// <param name="key">The key in its SSH encoding.</param>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    internal async Task<IReadOnlyList<Certificate>> ForAsync(ReadOnlyMemory<byte> key) =>
        [
            .. (await AllAsync().ConfigureAwait(false)).Where(each =>
                each.KeyBlob.Span.SequenceEqual(key.Span)
            ),
        ];

    /// <summary>Returns all that can be used.</summary>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    internal async Task<IReadOnlyList<Certificate>> AllAsync()
    {
        if (_all is not null)
        {
            return _all;
        }
        List<Certificate> all = [];
        foreach (var path in paths)
        {
            var (certificate, reason) = await CertificateFile
                .ReadAsync(path, timer.Now, os, timer.Token)
                .ConfigureAwait(false);
            var shown = ShownText.Of(path);
            if (certificate is null)
            {
                log.Warning($"Not used: {shown}. {ShownText.Of(reason ?? "It does not exist.")}");
                continue;
            }
            log.Information($"Read the certificate {shown}: {certificate}");
            all.Add(certificate);
        }
        return _all = all;
    }
}
