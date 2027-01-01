using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.HostKeys;

/// <summary>
/// The checks of a host's certificate. Whether a key is revoked is not one of them: that counts for plain keys
/// too and wins over everything here, so <see cref="HostKeyVerdict"/> looks first.
/// </summary>
internal sealed class CertificateCheck
{
    private readonly KnownHostsName _name;
    private readonly DateTimeOffset _now;

    /// <summary>Whether the authority's signature was verified; false for a kind we do not take.</summary>
    private readonly bool _isVerified;

    /// <summary>
    /// Verifies the authority's signature, before any other field counts, and then the role. It says nothing
    /// about whether the user trusts the authority.
    /// </summary>
    /// <param name="certificate">The certificate.</param>
    /// <param name="name">The host, as the user named it.</param>
    /// <param name="now">The time.</param>
    /// <exception cref="ProtocolException">The signature is wrong, or the certificate is not for hosts.</exception>
    internal CertificateCheck(Certificate certificate, KnownHostsName name, DateTimeOffset now)
    {
        Certificate = certificate;
        _name = name;
        _now = now;
        _isVerified = VerifySignature(certificate);
        if (certificate.Role != CertificateRole.Host)
        {
            throw new ProtocolException("The host shows a certificate that is not for hosts.");
        }
    }

    internal Certificate Certificate { get; }

    /// <summary>Finds the first reason why the certificate does not vouch for the host.</summary>
    /// <param name="lines">The lines about this host and port, of every file.</param>
    /// <returns>Null when the certificate is valid.</returns>
    internal SshCertificateProblem? FindProblem(IEnumerable<KnownHostsLine> lines)
    {
        if (
            !_isVerified
            || !lines.Any(line =>
                line.Kind == LineKind.Authority && line.Key?.Is(Certificate.Authority) == true
            )
        )
        {
            return SshCertificateProblem.UnknownAuthority;
        }
        var steps = 0L;
        if (!Certificate.Principals.Any(principal => _name.IsNamedBy(principal.Span, ref steps)))
        {
            return SshCertificateProblem.OtherName;
        }
        if (!Certificate.IsValidAt(_now))
        {
            return SshCertificateProblem.OutsideValidity;
        }
        // None is defined for hosts.
        return Certificate.CriticalOptions.Count > 0
            ? SshCertificateProblem.UnsupportedCondition
            : null;
    }

    /// <summary>Says for the log why the certificate does not count.</summary>
    internal string Explain(SshCertificateProblem problem) =>
        problem switch
        {
            SshCertificateProblem.UnknownAuthority => (
                _isVerified
                    ? "its authority is not known for this host"
                    : "its authority's key or signature is of a kind that is not used"
            ) + $": {Certificate.AuthorityType} {Certificate.AuthorityFingerprint}",
            SshCertificateProblem.OtherName when Certificate.Principals.Count == 0 =>
                "it names no host",
            SshCertificateProblem.OtherName => $"it is for {Certificate.ShownPrincipals}",
            SshCertificateProblem.OutsideValidity => "it is not valid now",
            _ => $"it requires {Certificate.ShownOptions}",
        };

    /// <summary>
    /// False for an authority on a security token, of a type we do not use or with a short RSA key, and for
    /// SHA-1, also with a host for which the user allows weak algorithms.
    /// </summary>
    private static bool VerifySignature(Certificate certificate)
    {
        PublicKey authority;
        try
        {
            authority = PublicKey.Parse(certificate.Authority.Span);
        }
        catch (ProtocolException e) when (e is UnknownKeyTypeException or ShortKeyException)
        {
            // It can be whole, so the host broke no rule.
            return false;
        }
        var algorithm = new WireReader(certificate.Signature.Span).ReadName();
        if (authority.Rsa is not null && Signatures.IsSha1(algorithm))
        {
            return false;
        }
        Signatures.Verify(
            authority,
            algorithm,
            certificate.Signed.Span,
            certificate.Signature.Span
        );
        return true;
    }
}
