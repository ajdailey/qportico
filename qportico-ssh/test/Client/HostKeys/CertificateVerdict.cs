using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.HostKeys;

namespace QPortico.Ssh.Tests.Client.HostKeys;

/// <summary>Judges a certificate by lines of a known-hosts file, without a file.</summary>
internal static class CertificateVerdict
{
    /// <summary>The time of every verdict.</summary>
    internal static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    internal static HostKeyVerdict At(
        string host,
        int port,
        Certificate certificate,
        params string[] lines
    )
    {
        var name = new KnownHostsName(host, port);
        return HostKeyVerdict.Judge(
            certificate.Key!,
            new CertificateCheck(certificate, name, Now),
            new SshTarget(host, "someone", port) { KnownHosts = [] },
            [
                new KnownHostsContent(
                    "mock",
                    [
                        .. lines
                            .Select(line => KnownLine.Read(Encoding.UTF8.GetBytes(line), name))
                            .OfType<KnownHostsLine>(),
                    ],
                    HasHashed: false
                ),
            ],
            CancellationToken.None
        );
    }
}
