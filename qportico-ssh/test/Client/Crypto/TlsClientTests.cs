using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using static QPortico.Core.Ssh.SshProxyCertificateProblem;
using ProtocolVersion = Org.BouncyCastle.Tls.ProtocolVersion;

#pragma warning disable CA5398 // The tests are about the versions.

namespace QPortico.Ssh.Tests.Client.Crypto;

public sealed class TlsClientTests : IAsyncDisposable, IClassFixture<KeyFileCheck>
{
    private const string _name = "proxy.mock.test";

    private readonly MockAuthority _authority = new();
    private readonly DuplexStream _near;
    private readonly DuplexStream _far;

    public TlsClientTests() => (_near, _far) = DuplexStream.Create();

    public async ValueTask DisposeAsync()
    {
        await _authority.DisposeAsync();
        await _near.DisposeAsync();
        await _far.DisposeAsync();
    }

    [Theory]
    [InlineData("1.2", _name)]
    [InlineData("1.3", _name)]
    [InlineData("1.2", _name, _name + ".")]
    [InlineData("1.2", "*.mock.test", _name)]
    [InlineData("1.2", "xn--mck-sna.test", "m\u00f6ck.test")]
    [InlineData("1.2", "192.0.2.7")]
    [InlineData("1.2", "2001:db8::1")]
    [InlineData("1.2", "fe80::1", "fe80::1%1")]
    public async Task A_certificate_of_a_trusted_authority_for_the_name_is_taken(
        string version,
        string host,
        string? typed = null
    )
    {
        Assert.SkipWhen(
            typed?.Contains('%') == true && !OperatingSystem.IsLinux(),
            "What this system does with a zone is not known."
        );
        // A system without TLS 1.3 takes 1.2 from a server that has both.
        var server = _authority.Serve(
            _far,
            _authority.Issue(host),
            version == "1.2" ? ProtocolVersion.TLSv12 : null
        );
        var serving = server.HandshakeAsync(CancellationToken.None);

        await using var secure = await OpenAsync(_authority.Client, typed ?? host);
        await serving.Bounded();

        await server.WriteAsync("mock"u8.ToArray(), CancellationToken.None);
        var read = new byte[4];
        await secure.ReadExactlyAsync(read, CancellationToken.None).AsTask().Bounded();
        Assert.Equal("mock"u8.ToArray(), read);
    }

    public static TheoryData<
        bool,
        string,
        string,
        int,
        string,
        SshProxyCertificateProblem[]
    > Refused
    {
        get
        {
            var data =
                new TheoryData<bool, string, string, int, string, SshProxyCertificateProblem[]>();
            foreach (var isVersion12 in new[] { true, false })
            {
                data.Add(
                    isVersion12,
                    "own",
                    "other.mock.test",
                    50,
                    MockAuthority.ForServers,
                    [OtherName]
                );
                data.Add(
                    isVersion12,
                    "own",
                    _name,
                    -10,
                    MockAuthority.ForServers,
                    [OutsideValidity]
                );
                data.Add(
                    isVersion12,
                    "own",
                    _name,
                    150,
                    MockAuthority.ForServers,
                    [OutsideValidity]
                );
                data.Add(isVersion12, "own", _name, 50, MockAuthority.ForClients, [Other]);
                data.Add(
                    isVersion12,
                    "none",
                    _name,
                    50,
                    MockAuthority.ForServers,
                    [UnknownAuthority]
                );
                data.Add(
                    isVersion12,
                    "none",
                    _name,
                    -10,
                    MockAuthority.ForServers,
                    [UnknownAuthority, OutsideValidity]
                );
                // .NET says no more than that there is another fault.
                data.Add(
                    isVersion12,
                    "none",
                    "other.mock.test",
                    -10,
                    MockAuthority.ForServers,
                    [OtherName, Other]
                );
                data.Add(
                    isVersion12,
                    "system",
                    _name,
                    50,
                    MockAuthority.ForServers,
                    [UnknownAuthority]
                );
            }
            return data;
        }
    }

    /// <summary>The client the program uses trusts the system's authorities, so none of ours.</summary>
    [Theory]
    [MemberData(nameof(Refused))]
    public async Task Any_other_certificate_is_refused_with_its_reasons(
        bool isVersion12,
        string trusts,
        string host,
        int daysLeft,
        string usage,
        SshProxyCertificateProblem[] problems
    )
    {
        await using var stranger = new MockAuthority();
        var version = isVersion12 ? ProtocolVersion.TLSv12 : null;
        var client = trusts switch
        {
            "own" => _authority.Client,
            "none" => stranger.Client,
            _ => new TlsClient(),
        };
        var server = _authority.Serve(_far, _authority.Issue(host, daysLeft, usage), version);
        var serving = server.HandshakeAsync(CancellationToken.None);

        var e = await Assert.ThrowsAsync<TlsCertificateException>(() => OpenAsync(client, _name));

        Assert.Equal(problems, e.Problems);
        // The connection is closed, and nothing of ours came through it.
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await serving.Bounded();
            var read = new byte[1];
            await server.ReadExactlyAsync(read, CancellationToken.None).AsTask().Bounded();
        });
        Assert.Equal(
            0,
            await _far.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded()
        );
    }

    /// <summary>
    /// An authority need not check the common name as the name of a host (RFC 9525), and .NET takes it on Linux
    /// when no name of the right kind, or no address that fits, is in the certificate. A system that refuses it
    /// itself can call it another name.
    /// </summary>
    [Theory]
    [InlineData(_name, "none", true)]
    [InlineData(_name, "none", false)]
    [InlineData(_name, "mail", false)]
    [InlineData(_name, "other kind", false)]
    [InlineData("192.0.2.7", "none", false)]
    [InlineData("192.0.2.7", "other kind", false)]
    [InlineData(_name, "other.mock.test", false, true)]
    [InlineData("192.0.2.7", "198.51.100.9", false, true)]
    [InlineData("192.0.2.7", "2001:db8::9", false, true)]
    [InlineData("2001:db8::1", "2001:db8::9", false, true)]
    [InlineData("2001:db8::1", "192.0.2.7", true, true)]
    [InlineData("192.0.2.7", "other.mock.test", false, true, "192.0.2.7.")]
    [InlineData("192.0.2.7", "other.mock.test", false, true, "\uff11\uff19\uff12.0.2.7")]
    [InlineData("192.0.2.7", "other.mock.test", false, true, "192.0.2.7\u3002")]
    public async Task The_common_name_is_no_name_of_a_host(
        string host,
        string onlyCommon,
        bool isVersion12,
        bool isOther = false,
        string? typed = null
    )
    {
        var server = _authority.Serve(
            _far,
            _authority.Issue(host, onlyCommon: onlyCommon),
            isVersion12 ? ProtocolVersion.TLSv12 : null
        );
        var serving = server.HandshakeAsync(CancellationToken.None);

        var e = await Assert.ThrowsAsync<TlsCertificateException>(() =>
            OpenAsync(_authority.Client, typed ?? host)
        );

        var problem = Assert.Single(e.Problems);
        Assert.True(
            problem == (isOther ? OtherName : NoName)
                || (problem == OtherName && !OperatingSystem.IsLinux()),
            problem.ToString()
        );
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await serving.Bounded();
            var read = new byte[1];
            await server.ReadExactlyAsync(read, CancellationToken.None).AsTask().Bounded();
        });
    }

    /// <summary>The certificate names an address for the revocation list and the authority. Nobody calls there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_check_makes_no_connection(bool isTrusted)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await using var stranger = new MockAuthority();
        var certificate = _authority.Issue(_name, download: $"http://127.0.0.1:{port}/mock");
        var serving = _authority.Serve(_far, certificate).HandshakeAsync(CancellationToken.None);

        if (isTrusted)
        {
            await using var secure = await OpenAsync(_authority.Client, _name);
            await serving.Bounded();
        }
        else
        {
            await Assert.ThrowsAsync<TlsCertificateException>(() =>
                OpenAsync(stranger.Client, _name)
            );
            // The client looks at the certificate last, so for the server all can be well.
            _ = await Record.ExceptionAsync(() => serving.Bounded());
        }

        // The first one to call is the test.
        using var marker = new TcpClient();
        await marker.ConnectAsync(IPAddress.Loopback, port, CancellationToken.None);
        using var first = await listener.AcceptTcpClientAsync(CancellationToken.None);
        // Only the port: one side can have the address in its IPv6 form.
        Assert.Equal(PortOf(marker.Client.LocalEndPoint), PortOf(first.Client.RemoteEndPoint));
        Assert.False(listener.Pending());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_proxy_that_asks_for_a_certificate_gets_none(bool isVersion12)
    {
        var server = _authority.Serve(
            _far,
            _authority.Issue(_name),
            isVersion12 ? ProtocolVersion.TLSv12 : null,
            asksClient: true
        );
        var serving = server.HandshakeAsync(CancellationToken.None);

        await using var secure = await OpenAsync(_authority.Client, _name);
        await serving.Bounded();

        Assert.Equal(0, server.ClientCertificates);
    }

    [Theory]
    [InlineData("HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n")]
    [InlineData("SSH-2.0-mock\r\n")]
    // An alert: there is no version or cipher both sides have.
    [InlineData("\u0015\u0003\u0003\0\u0002\u0002\u0028")]
    public async Task What_does_not_speak_TLS_is_told_apart(string answer)
    {
        var opening = OpenAsync(_authority.Client, _name);
        await ReadHelloAsync();
        await _far.WriteAsync(answer.Select(c => (byte)c).ToArray(), CancellationToken.None);

        await Assert.ThrowsAsync<ProtocolException>(() => opening);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\u0016\u0003\u0003")]
    public async Task An_end_within_the_handshake_is_the_end_of_the_connection(string answer)
    {
        var opening = OpenAsync(_authority.Client, _name);
        await ReadHelloAsync();
        await _far.WriteAsync(answer.Select(c => (byte)c).ToArray(), CancellationToken.None);
        _far.Dispose();

        await Assert.ThrowsAnyAsync<IOException>(() => opening);
    }

    /// <summary>Reads the versions out of the first message (RFC 8446 Sec 4.2.1).</summary>
    [Fact]
    public async Task Only_TLS_1_2_and_1_3_are_offered()
    {
        var opening = OpenAsync(_authority.Client, _name);
        var hello = await ReadHelloAsync();
        _far.Dispose();
        await Assert.ThrowsAnyAsync<IOException>(() => opening);

        var at = 5 + 4 + 2 + 32;
        at += 1 + hello[at];
        at += 2 + BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(at));
        at += 1 + hello[at];
        at += 2;
        var versions = new List<int>();
        while (at < hello.Length)
        {
            var type = BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(at));
            var length = BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(at + 2));
            if (type == 43)
            {
                for (var i = at + 5; i < at + 4 + length; i += 2)
                {
                    versions.Add(BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(i)));
                }
            }
            at += 4 + length;
        }
        // A client without TLS 1.3 names its highest version in the header alone.
        Assert.Equal(versions.Count == 0 ? [] : [0x0304, 0x0303], versions.Order().Reverse());
        Assert.Equal(0x0303, BinaryPrimitives.ReadUInt16BigEndian(hello.AsSpan(9)));
    }

    /// <summary>A system can forbid old versions itself, and then no handshake shows what we allow.</summary>
    [Fact]
    public void The_options_leave_no_way_around_the_check()
    {
        var options = TlsClient.CreateOptions(_name, TlsClient.CreatePolicy());

        Assert.Equal(SslProtocols.Tls12 | SslProtocols.Tls13, options.EnabledSslProtocols);
        Assert.False(options.AllowRenegotiation);
        Assert.False(options.AllowTlsResume);
        Assert.Null(options.RemoteCertificateValidationCallback);
        Assert.Null(options.ClientCertificates);
        Assert.Null(options.LocalCertificateSelectionCallback);
    }

    /// <summary>The words of .NET this rests on; a version of .NET with others has to fail here.</summary>
    [Theory]
    [InlineData(
        "mock: RemoteCertificateNameMismatch, RemoteCertificateChainErrors",
        "OtherName Other"
    )]
    [InlineData(
        "mock: NotTimeValid, PartialChain, UntrustedRoot",
        "UnknownAuthority OutsideValidity"
    )]
    [InlineData("mock: RemoteCertificateNotAvailable", "Other")]
    [InlineData("mock: Revoked", "Other")]
    [InlineData("Authentication failed, see inner exception.", "")]
    [InlineData("mock: 1", "")]
    [InlineData("", "")]
    public void The_reasons_are_found_in_the_message(string message, string problems) =>
        Assert.Equal(problems, string.Join(' ', TlsClient.ProblemsIn(message)));

    private static int PortOf(EndPoint? end) => Assert.IsType<IPEndPoint>(end).Port;

    /// <summary>One record of the client; its length is in the header.</summary>
    private async Task<byte[]> ReadHelloAsync()
    {
        var header = new byte[5];
        await _far.ReadExactlyAsync(header, CancellationToken.None).AsTask().Bounded();
        var rest = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3))];
        await _far.ReadExactlyAsync(rest, CancellationToken.None).AsTask().Bounded();
        return [.. header, .. rest];
    }

    private Task<Stream> OpenAsync(TlsClient client, string host) =>
        client.OpenAsync(_near, host, CancellationToken.None).Bounded();
}
