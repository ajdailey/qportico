using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Tls;
using Org.BouncyCastle.Tls.Crypto;
using Org.BouncyCastle.Tls.Crypto.Impl.BC;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>A certificate for a server, and its key. Both are only in this process's memory.</summary>
/// <param name="Encoded">The certificate.</param>
/// <param name="Key">The private key.</param>
internal sealed record MockTlsCertificate(byte[] Encoded, AsymmetricKeyParameter Key);

/// <summary>
/// The server's end of a TLS connection, from BouncyCastle. <c>SslStream</c> as a server needs a key that Windows
/// has written to a file of the account, and has no TLS 1.3 on macOS.
/// </summary>
/// <param name="stream">The connection. This object closes it.</param>
/// <param name="certificate">What it shows.</param>
/// <param name="version">The only version it speaks; null for TLS 1.2 and 1.3.</param>
/// <param name="asksClient">Whether it asks the client for a certificate.</param>
internal sealed class MockTlsServer(
    Stream stream,
    MockTlsCertificate certificate,
    ProtocolVersion? version = null,
    bool asksClient = false
) : Stream
{
    private readonly TlsServerProtocol _protocol = new();
    private readonly Peer _peer = new(certificate, version, asksClient);
    private readonly byte[] _read = new byte[16 * 1024];

    /// <summary>Held while the protocol is used and what it made is written, so that records keep their order.</summary>
    private readonly SemaphoreSlim _gate = new(1);
    private Task _handshake = Task.CompletedTask;

    /// <summary>The number of certificates the client has shown; null when it was not asked.</summary>
    internal int? ClientCertificates => _peer.ClientCertificates;

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>Waits for the client and makes the connection secure. <see cref="DisposeAsync"/> ends it.</summary>
    /// <exception cref="IOException">The client has refused or gone.</exception>
    internal Task HandshakeAsync(CancellationToken cancel) =>
        _handshake = RunHandshakeAsync(cancel);

    private async Task RunHandshakeAsync(CancellationToken cancel)
    {
        _protocol.Accept(_peer);
        while (_protocol.IsHandshaking)
        {
            if (!await FillAsync(cancel))
            {
                throw new EndOfStreamException("The client has gone during the handshake.");
            }
        }
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        while (_protocol.GetAvailableInputBytes() == 0)
        {
            if (!await FillAsync(cancellationToken))
            {
                return 0;
            }
        }
        var bytes = new byte[Math.Min(buffer.Length, _protocol.GetAvailableInputBytes())];
        var count = _protocol.ReadInput(bytes, 0, bytes.Length);
        bytes.AsMemory(0, count).CopyTo(buffer);
        return count;
    }

    public override ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    ) => new(UseAsync(() => _protocol.WriteApplicationData(buffer.Span), cancellationToken));

    /// <summary>Gives the protocol what comes next.</summary>
    /// <returns>False when the connection has ended.</returns>
    private async Task<bool> FillAsync(CancellationToken cancel)
    {
        var count = await stream.ReadAsync(_read, cancel);
        if (count > 0)
        {
            await UseAsync(() => _protocol.OfferInput(_read, 0, count), cancel);
        }
        return count > 0;
    }

    /// <summary>Uses the protocol and sends what it has made, an alert before an exception too.</summary>
    private async Task UseAsync(Action use, CancellationToken cancel)
    {
        await _gate.WaitAsync(cancel);
        try
        {
            try
            {
                use();
            }
            finally
            {
                var made = new byte[_protocol.GetAvailableOutputBytes()];
                if (_protocol.ReadOutput(made, 0, made.Length) > 0)
                {
                    await stream.WriteAsync(made, cancel);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>Closes the connection and waits for the end of a handshake that still runs.</summary>
    public override async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync();
        _ = await Record.ExceptionAsync(() => _handshake.Bounded());
        Assert.True(_handshake.IsCompleted);
        _gate.Dispose();
        await base.DisposeAsync();
    }

    /// <summary>What the server wants and shows.</summary>
    private sealed class Peer(MockTlsCertificate shown, ProtocolVersion? version, bool asksClient)
        : DefaultTlsServer(new BcTlsCrypto())
    {
        private static readonly SignatureAndHashAlgorithm _ecdsa =
            SignatureAndHashAlgorithm.GetInstance(HashAlgorithm.sha256, SignatureAlgorithm.ecdsa);

        internal int? ClientCertificates { get; private set; }

        protected override ProtocolVersion[] GetSupportedVersions() =>
            version is null ? [ProtocolVersion.TLSv13, ProtocolVersion.TLSv12] : [version];

        protected override int[] GetSupportedCipherSuites() =>
            [
                CipherSuite.TLS_AES_256_GCM_SHA384,
                CipherSuite.TLS_AES_128_GCM_SHA256,
                CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384,
                CipherSuite.TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256,
            ];

        public override TlsCredentials GetCredentials()
        {
            var crypto = (BcTlsCrypto)Crypto;
            var chain = IsVersion13
                ? new Certificate(
                    [],
                    [new CertificateEntry(new BcTlsCertificate(crypto, shown.Encoded), null)]
                )
                : new Certificate([new BcTlsCertificate(crypto, shown.Encoded)]);
            return new BcDefaultTlsCredentialedSigner(
                new TlsCryptoParameters(m_context),
                crypto,
                shown.Key,
                chain,
                _ecdsa
            );
        }

        public override CertificateRequest? GetCertificateRequest() =>
            !asksClient ? null
            : IsVersion13 ? new CertificateRequest([], [_ecdsa], null, null)
            : new CertificateRequest([ClientCertificateType.ecdsa_sign], [_ecdsa], null);

        public override void NotifyClientCertificate(Certificate clientCertificate) =>
            ClientCertificates = clientCertificate.Length;

        private bool IsVersion13 => m_context.ServerVersion.Equals(ProtocolVersion.TLSv13);
    }
}
