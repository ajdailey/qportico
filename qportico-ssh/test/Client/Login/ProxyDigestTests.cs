using System.Text;
using System.Threading.Channels;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>What a proxy gets that changes what it wants. The test plays it, one connection after the other.</summary>
public sealed class ProxyDigestTests : IDisposable, IDialer
{
    private const string _ok = "HTTP/1.1 200 OK\r\n\r\n";
    private const string _basic = "Basic realm=a";
    private const string _digest = "Digest realm=a, nonce=b, qop=auth, algorithm=SHA-256";
    private const string _stale = _digest + ", stale=true";

    private readonly Channel<DuplexStream> _dialed = Channel.CreateUnbounded<DuplexStream>();
    private readonly List<IDisposable> _made = [];
    private readonly Questions _questions = new()
    {
        ProxyPasswords = ["mock-1", "mock-2", "mock-3"],
    };
    private readonly LoginTimer _timer = new(
        TestSettings.Bound,
        new ManualTime(),
        CancellationToken.None
    );
    private readonly TestLog _log = new();
    private readonly ProxyDialer _dialer;

    public ProxyDigestTests() =>
        _dialer = new ProxyDialer(
            new SshProxy(SshProxyKind.Http, "mock-proxy", 3128, "me"),
            this,
            new LoginQuestions(_questions, _timer),
            _timer,
            new TlsClient(),
            _log
        );

    public void Dispose()
    {
        _dialer.Dispose();
        _made.ForEach(each => each.Dispose());
        _timer.Dispose();
    }

    Task<Dialed> IDialer.DialAsync(string host, int port, TimeSpan left, CancellationToken cancel)
    {
        var (near, far) = DuplexStream.Create();
        _made.AddRange([near, far]);
        Assert.True(_dialed.Writer.TryWrite(far));
        return Task.FromResult(new Dialed(near, "mock", null));
    }

    [Fact]
    public async Task A_digest_goes_before_the_password_itself()
    {
        var dialing = DialAsync();
        await AnswerAsync(Wants(_basic, _digest));

        Assert.Contains(
            " Digest username=\"me\"",
            await AnswerAsync(_ok),
            StringComparison.Ordinal
        );
        await dialing.Bounded();

        CheckAsked("Digest 1");
    }

    /// <summary>Someone in the middle can take the digest out of the answer to get the password.</summary>
    [Theory]
    [InlineData(_basic)]
    [InlineData(_basic, "Digest realm=a, nonce=b, qop=auth, algorithm=mock")]
    public async Task After_a_digest_the_password_itself_goes_out_only_after_a_question_that_says_so(
        params string[] then
    )
    {
        var dialing = DialAsync();
        await AnswerAsync(Wants(_digest));
        await AnswerAsync(Wants(then));
        var third = await AnswerAsync(Wants(_basic));
        Assert.Contains(Basic("mock-2"), third, StringComparison.Ordinal);
        Assert.Contains(Basic("mock-3"), await AnswerAsync(_ok), StringComparison.Ordinal);
        await dialing.Bounded();

        CheckAsked("Digest 1", "PasswordAfterDigest 2", "PasswordAfterDigest 3");
        Assert.All(_questions.Texts.Take(2).SelectMany(text => text), c => Assert.Equal('\0', c));
    }

    /// <summary>The user could think that the proxy has nothing better.</summary>
    [Theory]
    [InlineData(_basic, "Digest realm=a, nonce=b, qop=auth, algorithm=mock")]
    [InlineData(_basic + "\r\nProxy-Authenticate : " + _digest)]
    [InlineData("Basic realm=\"a, " + _digest)]
    public async Task The_question_and_the_log_say_that_a_digest_cannot_be_used(
        params string[] logins
    )
    {
        var dialing = DialAsync();
        await AnswerAsync(Wants(logins));
        Assert.Contains(Basic("mock-1"), await AnswerAsync(_ok), StringComparison.Ordinal);
        await dialing.Bounded();

        CheckAsked("PasswordBesideDigest 1");
        Assert.Contains(_log.Lines, line =>
            line.EndsWith("Its offer of Digest cannot be used", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("SHA-256", "Sha256")]
    [InlineData("MD5-sess", "Md5")]
    public async Task The_log_names_the_hash(string algorithm, string expected)
    {
        var dialing = DialAsync();
        await AnswerAsync(Wants($"Digest realm=a, nonce=b, qop=auth, algorithm={algorithm}"));
        await AnswerAsync(_ok);
        await dialing.Bounded();

        Assert.Equal(
            [$"The proxy http://mock-proxy:3128 wants a password; it gets: Digest, {expected}"],
            _log.Lines
        );
    }

    /// <summary>A false proxy takes any login.</summary>
    [Theory]
    [InlineData("rspauth=\"00\"")]
    [InlineData("qop=auth,\r\n rspauth=\"00\"")]
    [InlineData("rspauth=\"never closed")]
    public async Task A_wrong_proof_is_a_failure_of_its_own(string proof)
    {
        var dialing = DialAsync();
        await AnswerAsync(Wants(_digest));
        await AnswerAsync($"HTTP/1.1 200 OK\r\nProxy-Authentication-Info: {proof}\r\n\r\n");

        var e = await Assert.ThrowsAsync<SshException>(() => dialing.Bounded());

        Assert.Equal(SshFailure.ProxyNotProven, e.Failure);
        CheckAsked("Digest 1");
    }

    /// <summary>A proxy can leave the line out, so without a proof in it, it says nothing about the proxy.</summary>
    [Fact]
    public async Task A_damaged_line_without_a_proof_ends_nothing()
    {
        var dialing = DialAsync();
        await AnswerAsync(Wants(_digest));

        await AnswerAsync("HTTP/1.1 200 OK\r\nProxy-Authentication-Info: nextnonce=abc==\r\n\r\n");

        await dialing.Bounded();
        Assert.Contains("without a proof", Assert.Single(_log.Warnings), StringComparison.Ordinal);
    }

    /// <summary>A second connection of the login keeps to what the user was told.</summary>
    [Fact]
    public async Task A_second_connection_gets_a_digest_again()
    {
        var first = DialAsync();
        await AnswerAsync(Wants(_digest));
        Assert.Contains("nc=00000001", await AnswerAsync(_ok), StringComparison.Ordinal);
        await first.Bounded();

        var second = DialAsync();
        Assert.Contains("nc=00000002", await AnswerAsync(Wants(_stale)), StringComparison.Ordinal);
        Assert.Contains("nc=00000001", await AnswerAsync(_ok), StringComparison.Ordinal);
        await second.Bounded();

        CheckAsked("Digest 1");
    }

    [Fact]
    public async Task A_proxy_that_finds_every_login_too_old_is_left()
    {
        var dialing = DialAsync();
        // The first one is no answer to a login, whatever it says.
        await AnswerAsync(Wants(_stale));
        for (var i = 0; i <= ProxyDialer.MostStale; i++)
        {
            Assert.Contains(" Digest ", await AnswerAsync(Wants(_stale)), StringComparison.Ordinal);
        }

        var e = await Assert.ThrowsAsync<SshException>(() => dialing.Bounded());

        Assert.Equal(SshFailure.ProxyLoginRefused, e.Failure);
        CheckAsked("Digest 1");
    }

    /// <summary>Another realm or hash is not the login the user gave the password for.</summary>
    [Theory]
    [InlineData(_digest)]
    [InlineData("Digest realm=c, nonce=b, qop=auth, algorithm=SHA-256, stale=true")]
    [InlineData("Digest realm=a, nonce=b, qop=auth, algorithm=MD5, stale=true", "OtherDigest")]
    public async Task Any_other_challenge_is_a_new_question(string then, string login = "Digest")
    {
        var dialing = DialAsync();
        await AnswerAsync(Wants(_digest));
        await AnswerAsync(Wants(then));
        await AnswerAsync(_ok);
        await dialing.Bounded();

        CheckAsked("Digest 1", $"{login} 2");
    }

    /// <summary>Someone in the middle can change the hash to one that is faster to try passwords on.</summary>
    [Fact]
    public async Task Another_hash_than_the_first_shows_in_each_question()
    {
        const string other = "Digest realm=a, nonce=b, qop=auth";
        var dialing = DialAsync();
        await AnswerAsync(Wants(_digest));
        await AnswerAsync(Wants(other));
        await AnswerAsync(Wants(other));
        await AnswerAsync(_ok);
        await dialing.Bounded();

        CheckAsked("Digest 1", "OtherDigest 2", "OtherDigest 3");
    }

    private void CheckAsked(params string[] questions) =>
        Assert.Equal(
            questions.Select(each => $"proxy {each} http://mock-proxy:3128"),
            _questions.Asked
        );

    private async Task<Dialed> DialAsync()
    {
        var dialed = await _dialer.DialAsync("mock.example", 22, _timer.Left, _timer.Token);
        _made.Add(dialed.Stream);
        return dialed;
    }

    /// <summary>Takes the next connection, reads its request and answers.</summary>
    private async Task<string> AnswerAsync(string answer)
    {
        var far = await _dialed.Reader.ReadAsync(CancellationToken.None).AsTask().Bounded();
        var buffer = new byte[4_096];
        var count = await far.ReadAsync(buffer, CancellationToken.None).AsTask().Bounded();
        await far.WriteAsync(Encoding.ASCII.GetBytes(answer), CancellationToken.None);
        return Encoding.ASCII.GetString(buffer, 0, count);
    }

    private static string Wants(params string[] logins) =>
        "HTTP/1.1 407 Login\r\n"
        + string.Concat(logins.Select(each => $"Proxy-Authenticate: {each}\r\n"))
        + "\r\n";

    private static string Basic(string password) =>
        "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("me:" + password)) + "\r\n";
}
