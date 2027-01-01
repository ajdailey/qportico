using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>The proxy closes once it has shown its certificate, so that our next write fails.</summary>
public sealed class TlsLostWriteTests : IAsyncDisposable
{
    private const string _name = "proxy.mock.test";

    /// <summary>With TLS 1.2 the proxy still has to answer our first lost message.</summary>
    private const string _noTls13 = ".NET has no TLS 1.3 on macOS.";

    private readonly MockAuthority _authority = new();
    private readonly DuplexStream _near;
    private readonly DuplexStream _far;
    private readonly LostWrites _lost;

    public TlsLostWriteTests()
    {
        (_near, _far) = DuplexStream.Create();
        _lost = new LostWrites(_near);
    }

    public async ValueTask DisposeAsync()
    {
        await _authority.DisposeAsync();
        await _lost.DisposeAsync();
        await _far.DisposeAsync();
    }

    /// <summary>
    /// On Windows the alert for a refused certificate is such a write. On Linux it is our last message of TLS 1.3,
    /// which goes out before the check.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task The_fault_of_the_certificate_survives(int messages)
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS() && messages == 1, _noTls13);
        _lost.Messages = messages;
        var certificate = _authority.Issue("other.mock.test");
        _ = _authority.Serve(_far, certificate).HandshakeAsync(CancellationToken.None);

        var e = await Record.ExceptionAsync(() => OpenAsync());

        Assert.Equal(
            [SshProxyCertificateProblem.OtherName],
            Assert.IsType<TlsCertificateException>(e).Problems
        );
    }

    /// <summary>The system accepts this one on Linux, so the fault is found by us.</summary>
    [Fact]
    public async Task The_missing_name_survives()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Another system can refuse it itself.");
        _lost.Messages = 1;
        var certificate = _authority.Issue(_name, onlyCommon: "none");
        _ = _authority.Serve(_far, certificate).HandshakeAsync(CancellationToken.None);

        var e = await Assert.ThrowsAsync<TlsCertificateException>(() => OpenAsync());

        Assert.Equal([SshProxyCertificateProblem.NoName], e.Problems);
    }

    /// <summary>With a good certificate nothing hides that the connection has ended.</summary>
    [Fact]
    public async Task With_a_good_certificate_the_end_shows()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), _noTls13);
        _lost.Messages = 1;
        _ = _authority.Serve(_far, _authority.Issue(_name)).HandshakeAsync(CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() => OpenAsync());
    }

    private Task<Stream> OpenAsync() =>
        _authority.Client.OpenAsync(_lost, _name, CancellationToken.None).Bounded();

    /// <summary>A stream whose writes fail after a number of messages, while reads go on.</summary>
    private sealed class LostWrites(Stream inner) : Stream
    {
        /// <summary>The messages that still go out; 0 loses only what is written without a wait.</summary>
        internal int Messages { get; set; }

        private int _written;

        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => inner.ReadAsync(buffer, cancellationToken);

        public override ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        ) =>
            Messages > 0 && ++_written > Messages
                ? throw new IOException("The mock connection was reset.")
                : inner.WriteAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new IOException("The mock connection was reset.");

        public override void Flush() { }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
