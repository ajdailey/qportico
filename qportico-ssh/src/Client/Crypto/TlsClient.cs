using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Puts TLS 1.2 or 1.3 around a stream. The system checks the certificate, and nothing here can overrule it. Beyond
/// that, the certificate must have a name, or the very address, in its <c>subjectAltName</c>.
/// </summary>
internal sealed class TlsClient
{
    /// <summary>
    /// The rules of the certificate check. Only a test sets it, for an authority of its own; an architecture rule
    /// holds that.
    /// </summary>
    internal Func<X509ChainPolicy> Policy { private get; init; } = CreatePolicy;

    /// <summary>Makes the connection secure. Nothing of the caller is sent before the certificate was accepted.</summary>
    /// <param name="stream">The connection. The result owns it, and a failure closes it.</param>
    /// <param name="host">The name or address the certificate has to be for.</param>
    /// <param name="cancel">Ends the attempt.</param>
    /// <exception cref="TlsCertificateException">The system does not accept the certificate.</exception>
    /// <exception cref="ProtocolException">The other side does not speak TLS as we do.</exception>
    /// <exception cref="IOException">The connection has ended.</exception>
    internal async Task<Stream> OpenAsync(Stream stream, string host, CancellationToken cancel)
    {
        var handshake = new HandshakeStream(stream);
        var secure = new SslStream(handshake);
        try
        {
            await secure
                .AuthenticateAsClientAsync(CreateOptions(host, Policy()), cancel)
                .ConfigureAwait(false);
            if (NameProblem(host, secure.RemoteCertificate) is { } problem)
            {
                throw new TlsCertificateException(
                    [problem],
                    new AuthenticationException("The host is not in the subjectAltName.")
                );
            }
            handshake.End();
            return secure;
        }
        catch (Exception e)
        {
            await secure.DisposeAsync().ConfigureAwait(false);
            if (e is not AuthenticationException)
            {
                throw;
            }
            var problems = ProblemsIn(e.Message);
            throw problems.Count > 0
                ? new TlsCertificateException(problems, e)
                : new ProtocolException("There is no TLS connection.", e);
        }
    }

    /// <summary>
    /// Finds what is wrong with the <c>subjectAltName</c> of an accepted certificate. A system can compare the
    /// common name, which authorities need not check as the name of a host (RFC 9525 Sec 2). For a name it does
    /// so when there is no DNS name; for an address .NET on Linux does so whenever no address fits, also when
    /// there are others. It also takes more spellings for an address than <see cref="IPAddress"/> does, such as one
    /// with a dot at its end. So a name is compared again, without the common name.
    /// </summary>
    /// <returns>Null when nothing is.</returns>
    private static SshProxyCertificateProblem? NameProblem(
        string host,
        X509Certificate? certificate
    )
    {
        const SshProxyCertificateProblem none = SshProxyCertificateProblem.NoName;
        if (certificate is null)
        {
            return none;
        }
        try
        {
            using var copy = new X509Certificate2(certificate);
            var names = copy.Extensions.OfType<X509SubjectAlternativeNameExtension>().ToList();
            if (!IPAddress.TryParse(host, out var address))
            {
                return !names.Any(each => each.EnumerateDnsNames().Any()) ? none
                    : copy.MatchesHostname(new IdnMapping().GetAscii(host), allowCommonName: false)
                        ? null
                    : SshProxyCertificateProblem.OtherName;
            }
            var addresses = names.SelectMany(each => each.EnumerateIPAddresses()).ToList();
            // The bytes alone: the zone of a link-local address is in no certificate.
            return addresses.Count == 0 ? none
                : addresses.Contains(new IPAddress(address.GetAddressBytes())) ? null
                : SshProxyCertificateProblem.OtherName;
        }
        catch (CryptographicException)
        {
            // The extension is damaged, so it names nothing.
            return none;
        }
        catch (ArgumentException)
        {
            // The comparison takes no such text as a name.
            return SshProxyCertificateProblem.OtherName;
        }
    }

    /// <summary>
    /// Neither a revocation list nor a missing certificate is fetched: that would be a connection the user did not
    /// ask for.
    /// </summary>
    internal static X509ChainPolicy CreatePolicy() =>
        new() { RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true };

    internal static SslClientAuthenticationOptions CreateOptions(
        string host,
        X509ChainPolicy policy
    ) =>
        new()
        {
            TargetHost = host,
            CertificateChainPolicy = policy,
#pragma warning disable CA5398 // The system's default can include older versions.
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
#pragma warning restore CA5398
            AllowRenegotiation = false,
            // A session kept for later could be used without a new look at the certificate.
            AllowTlsResume = false,
        };

    /// <summary>
    /// Finds the reasons in the message of .NET, which names them as <see cref="SslPolicyErrors"/> and
    /// <see cref="X509ChainStatusFlags"/>. It gives them in no other way but a callback that decides itself.
    /// </summary>
    internal static IReadOnlyList<SshProxyCertificateProblem> ProblemsIn(string message)
    {
        var names = message[(message.LastIndexOf(':') + 1)..]
            .Split(',', StringSplitOptions.TrimEntries);
        return [.. names.Select(ProblemOf).OfType<SshProxyCertificateProblem>().Distinct().Order()];
    }

    private static SshProxyCertificateProblem? ProblemOf(string name) =>
        name switch
        {
            nameof(SslPolicyErrors.RemoteCertificateNameMismatch) =>
                SshProxyCertificateProblem.OtherName,
            nameof(X509ChainStatusFlags.NotTimeValid) => SshProxyCertificateProblem.OutsideValidity,
            nameof(X509ChainStatusFlags.UntrustedRoot)
            or nameof(X509ChainStatusFlags.PartialChain) =>
                SshProxyCertificateProblem.UnknownAuthority,
            _ when Enum.GetNames<X509ChainStatusFlags>().Contains(name)
                    || Enum.GetNames<SslPolicyErrors>().Contains(name) =>
                SshProxyCertificateProblem.Other,
            _ => null,
        };
}

/// <summary>The system does not accept a certificate.</summary>
/// <param name="problems">Why, at least one.</param>
/// <param name="cause">Has the system's names of the reasons.</param>
internal sealed class TlsCertificateException(
    IReadOnlyList<SshProxyCertificateProblem> problems,
    Exception cause
) : Exception(cause.Message, cause)
{
    internal IReadOnlyList<SshProxyCertificateProblem> Problems => problems;
}
