using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>The test plays an HTTPS proxy, for one connection.</summary>
public sealed class ProxyTlsTests : IAsyncDisposable, IDialer, IClassFixture<KeyFileCheck>
{
    private const string _name = "proxy.mock.test";
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

    private readonly MockAuthority _authority = new();
    private readonly ManualTime _time = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly Questions _questions = new() { ProxyPasswords = ["mock"] };
    private readonly LoginTimer _timer;
    private readonly DuplexStream _near;
    private readonly DuplexStream _far;
    private readonly ProxyDialer _dialer;

    public ProxyTlsTests()
    {
        _timer = new LoginTimer(_limit, _time, _cancel.Token);
        (_near, _far) = DuplexStream.Create();
        _dialer = new ProxyDialer(
            new SshProxy(SshProxyKind.Https, _name, 443, "someone"),
            this,
            new LoginQuestions(_questions, _timer),
            _timer,
            _authority.Client,
            new TestLog()
        );
    }

    public async ValueTask DisposeAsync()
    {
        await _authority.DisposeAsync();
        _dialer.Dispose();
        await _near.DisposeAsync();
        await _far.DisposeAsync();
        _timer.Dispose();
        _cancel.Dispose();
    }

    Task<Dialed> IDialer.DialAsync(
        string host,
        int port,
        TimeSpan left,
        CancellationToken cancel
    ) => Task.FromResult(new Dialed(_near, "mock", null));

    /// <summary>The answer and the host's first bytes are one record.</summary>
    [Fact]
    public async Task What_the_host_sends_behind_the_answer_is_kept()
    {
        var dialing = DialAsync();
        var server = Serve(_name);
        await server.HandshakeAsync(CancellationToken.None).Bounded();
        Assert.StartsWith(
            "CONNECT mock.example:22 ",
            await ReadAsync(server),
            StringComparison.Ordinal
        );
        await server.WriteAsync(
            "HTTP/1.1 200 OK\r\n\r\nSSH-2.0-mock"u8.ToArray(),
            CancellationToken.None
        );

        await using var stream = (await dialing.Bounded()).Stream;

        var next = new byte[12];
        await stream.ReadExactlyAsync(next, CancellationToken.None).AsTask().Bounded();
        Assert.Equal("SSH-2.0-mock"u8.ToArray(), next);
        // The other way, after the login's token has ended.
        await _cancel.CancelAsync();
        await stream.WriteAsync("SSH"u8.ToArray(), CancellationToken.None);
        Assert.Equal("SSH", await ReadAsync(server));
    }

    [Fact]
    public async Task A_bad_certificate_ends_the_attempt_before_the_request()
    {
        var dialing = DialAsync();
        var server = Serve("other.mock.test");
        var serving = server.HandshakeAsync(CancellationToken.None);

        var e = await FailsAsync(dialing, SshFailure.ProxyCertificateRefused);

        Assert.Equal([SshProxyCertificateProblem.OtherName], e.ProxyCertificate);
        Assert.Empty(_questions.Asked);
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await serving.Bounded();
            Assert.NotEmpty(await ReadAsync(server));
        });
    }

    [Theory]
    [InlineData("HTTP/1.1 400 Bad Request\r\n\r\n", SshFailure.ProxyNotUnderstood)]
    [InlineData("", SshFailure.ProxyRefused)]
    public async Task A_proxy_without_TLS_is_no_HTTPS_proxy(string answer, SshFailure failure)
    {
        var dialing = DialAsync();
        await ReadHelloAsync();
        await _far.WriteAsync(Encoding.ASCII.GetBytes(answer), CancellationToken.None);
        _far.Dispose();

        var e = await FailsAsync(dialing, failure);

        Assert.Null(e.ProxyAnswer);
        Assert.Null(e.ProxyCertificate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_handshake_without_an_end_stops_with_the_clock_or_a_cancel(bool isCanceled)
    {
        var dialing = DialAsync();
        await ReadHelloAsync();

        if (isCanceled)
        {
            await _cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dialing.Bounded());
        }
        else
        {
            _time.Advance(_limit);
            var e = await FailsAsync(dialing, SshFailure.TimedOut);
            Assert.Equal(_limit, e.Limit);
        }

        Assert.Equal(
            0,
            await _far.ReadAsync(new byte[1], CancellationToken.None).AsTask().Bounded()
        );
    }

    private Task<Dialed> DialAsync() =>
        _dialer.DialAsync("mock.example", 22, _timer.Left, _timer.Token);

    private MockTlsServer Serve(string name) => _authority.Serve(_far, _authority.Issue(name));

    private static async Task<string> ReadAsync(MockTlsServer server)
    {
        var buffer = new byte[4_096];
        var count = await server.ReadAsync(buffer, CancellationToken.None).AsTask().Bounded();
        return Encoding.ASCII.GetString(buffer, 0, count);
    }

    private async Task ReadHelloAsync()
    {
        var header = new byte[5];
        await _far.ReadExactlyAsync(header, CancellationToken.None).AsTask().Bounded();
        var rest = new byte[(header[3] << 8) | header[4]];
        await _far.ReadExactlyAsync(rest, CancellationToken.None).AsTask().Bounded();
    }

    private static async Task<SshException> FailsAsync(Task<Dialed> dialing, SshFailure failure)
    {
        var e = await Assert.ThrowsAsync<SshException>(() => dialing.Bounded());
        Assert.True(e.Failure == failure, e.ToString());
        Assert.Equal(_name, e.Proxy?.Host);
        return e;
    }
}
