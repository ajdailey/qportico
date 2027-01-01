using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Org.BouncyCastle.Security;
using QPortico.Ssh.Client.Crypto;
using ProtocolVersion = Org.BouncyCastle.Tls.ProtocolVersion;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>
/// An authority for TLS certificates that only a test trusts. The system's stores are neither read for it nor
/// changed. It closes the servers it has made before it ends, however the test ends.
/// </summary>
internal sealed class MockAuthority : IAsyncDisposable
{
    internal const string ForServers = "1.3.6.1.5.5.7.3.1";
    internal const string ForClients = "1.3.6.1.5.5.7.3.2";

    private readonly List<MockTlsServer> _servers = [];
    private readonly X509Certificate2 _root;

    /// <summary>Without its key.</summary>
    private readonly X509Certificate2 _trusted;

    internal MockAuthority()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(
            // Two of one name would look like one with a false signature.
            $"CN=Mock Authority {Guid.NewGuid()}",
            key,
            HashAlgorithmName.SHA256
        );
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        var now = DateTimeOffset.UtcNow;
        _root = request.CreateSelfSigned(now.AddYears(-2), now.AddYears(2));
        _trusted = X509CertificateLoader.LoadCertificate(_root.RawData);
    }

    /// <summary>A client that trusts this authority and no other.</summary>
    internal TlsClient Client =>
        new()
        {
            Policy = () =>
            {
                var policy = TlsClient.CreatePolicy();
                policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                policy.CustomTrustStore.Add(_trusted);
                return policy;
            },
        };

    /// <summary>Makes a server, which this object closes.</summary>
    /// <param name="stream">The connection. The server closes it.</param>
    /// <param name="certificate">What it shows.</param>
    /// <param name="version">The only version it speaks; null for TLS 1.2 and 1.3.</param>
    /// <param name="asksClient">Whether it asks the client for a certificate.</param>
    internal MockTlsServer Serve(
        Stream stream,
        MockTlsCertificate certificate,
        ProtocolVersion? version = null,
        bool asksClient = false
    )
    {
        var server = new MockTlsServer(stream, certificate, version, asksClient);
        _servers.Add(server);
        return server;
    }

    /// <summary>Issues a certificate for one name or address. No system gets to hold its key.</summary>
    /// <param name="host">The name or address.</param>
    /// <param name="daysLeft">When it expires; it was valid for 100 days before that.</param>
    /// <param name="usage">What it is for.</param>
    /// <param name="download">Where a missing certificate and the revocation list are said to be.</param>
    /// <param name="onlyCommon">
    /// Names the host only in the common name, and beside it a <c>subjectAltName</c>: <c>none</c>, <c>mail</c> or
    /// <c>other kind</c> (an address for a name, a name for an address), or the name or address that stands there.
    /// Null names it as usual.
    /// </param>
    internal MockTlsCertificate Issue(
        string host,
        int daysLeft = 50,
        string usage = ForServers,
        string? download = null,
        string? onlyCommon = null
    )
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(
            $"CN={(onlyCommon is null ? "Mock Proxy" : host)}",
            key,
            HashAlgorithmName.SHA256
        );
        var names = new SubjectAlternativeNameBuilder();
        var named = onlyCommon switch
        {
            null => host,
            "other kind" => IPAddress.TryParse(host, out _) ? "other.mock.test" : "127.0.0.1",
            _ => onlyCommon,
        };
        if (onlyCommon == "mail")
        {
            names.AddEmailAddress("mock@mock.test");
        }
        else if (IPAddress.TryParse(named, out var address))
        {
            names.AddIpAddress(address);
        }
        else
        {
            names.AddDnsName(named);
        }
        if (onlyCommon != "none")
        {
            request.CertificateExtensions.Add(names.Build());
        }
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid(usage)], critical: false)
        );
        if (download is not null)
        {
            request.CertificateExtensions.Add(
                new X509AuthorityInformationAccessExtension([download], [download])
            );
            request.CertificateExtensions.Add(
                CertificateRevocationListBuilder.BuildCrlDistributionPointExtension([download])
            );
        }
        var end = DateTimeOffset.UtcNow.AddDays(daysLeft);
        using var issued = request.Create(
            _root,
            end.AddDays(-100),
            end,
            RandomNumberGenerator.GetBytes(8)
        );
        return new(issued.RawData, PrivateKeyFactory.CreateKey(key.ExportPkcs8PrivateKey()));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var server in _servers)
        {
            await server.DisposeAsync();
        }
        _trusted.Dispose();
        _root.Dispose();
    }
}
