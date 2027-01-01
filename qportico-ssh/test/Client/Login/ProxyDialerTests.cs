using System.Text;
using System.Threading.Channels;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>The test plays the proxy, one connection after the other.</summary>
public sealed class ProxyDialerTests : IDisposable, IDialer
{
    private const string _ok = "HTTP/1.1 200 OK\r\n\r\n";
    private const string _wantsLogin = "HTTP/1.1 407 Login\r\nProxy-Authenticate: Basic\r\n\r\n";
    private static readonly TimeSpan _second = TimeSpan.FromSeconds(1);

    private readonly Channel<DuplexStream> _dialed = Channel.CreateUnbounded<DuplexStream>();
    private readonly List<(string Host, int Port, TimeSpan Left)> _dials = [];
    private readonly List<IDisposable> _made = [];
    private readonly ManualTime _time = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly TestLog _log = new();
    private readonly LoginTimer _timer;
    private Exception? _failure;

    public ProxyDialerTests() => _timer = new LoginTimer(10 * _second, _time, _cancel.Token);

    public void Dispose()
    {
        _made.ForEach(each => each.Dispose());
        _timer.Dispose();
        _cancel.Dispose();
    }

    Task<Dialed> IDialer.DialAsync(string host, int port, TimeSpan left, CancellationToken cancel)
    {
        _dials.Add((host, port, left));
        if (_failure is not null)
        {
            throw _failure;
        }
        var (near, far) = DuplexStream.Create();
        _made.AddRange([near, far]);
        Assert.True(_dialed.Writer.TryWrite(far));
        return Task.FromResult(new Dialed(near, "mock", null));
    }

    [Fact]
    public async Task Only_the_proxy_is_dialed_and_the_host_named_to_it()
    {
        var dialer = Create(new Questions());
        var dialing = DialAsync(dialer);
        var far = await AcceptAsync();
        Assert.StartsWith(
            "CONNECT mock.example:22 ",
            await ReadAsync(far),
            StringComparison.Ordinal
        );
        await AnswerAsync(far, _ok + "SSH");

        var dialed = await SucceedAsync(dialing);

        var stream = dialed.Stream;
        var next = new byte[3];
        await stream.ReadExactlyAsync(next, CancellationToken.None).AsTask().Bounded();
        Assert.Equal("SSH"u8.ToArray(), next);
        Assert.Equal([("mock-proxy", 3128, 10 * _second)], _dials);
        Assert.Equal("mock.example:22 through http://mock-proxy:3128", dialed.Route);
        Assert.Null(dialed.Peer);
        // Later the connection belongs to others, and a cancel here does not close it.
        await _cancel.CancelAsync();
        await stream.WriteAsync(next, CancellationToken.None);
    }

    /// <summary>No connection is open while the user types, so the proxy cannot give up on it.</summary>
    [Fact]
    public async Task A_password_is_asked_for_only_when_the_proxy_wants_one()
    {
        DuplexStream? open = null;
        var questions = new Questions { ProxyPasswords = ["mock-wrong", "mock-right"] };
        var dialer = Create(questions);
        var dialing = DialAsync(dialer);

        open = await AcceptAsync();
        Assert.DoesNotContain("Authorization", await ReadAsync(open), StringComparison.Ordinal);
        Assert.Empty(questions.Asked);
        await AnswerAsync(open, _wantsLogin);
        await CheckClosedAsync(open);
        open = await AcceptAsync();
        Assert.Contains(Basic("mock-wrong"), await ReadAsync(open), StringComparison.Ordinal);
        await AnswerAsync(open, _wantsLogin);
        await CheckClosedAsync(open);
        open = await AcceptAsync();
        Assert.Contains(Basic("mock-right"), await ReadAsync(open), StringComparison.Ordinal);
        await AnswerAsync(open, _ok);
        await SucceedAsync(dialing);

        Assert.Equal(
            ["proxy password 1 http://mock-proxy:3128", "proxy password 2 http://mock-proxy:3128"],
            questions.Asked
        );
        Assert.All(questions.Texts.First(), c => Assert.Equal('\0', c));
        Assert.DoesNotContain(_log.Lines, line =>
            line.Contains("mock-r", StringComparison.Ordinal)
        );
        // The dialer.
        _made[0].Dispose();
        Assert.All(questions.Texts.Last(), c => Assert.Equal('\0', c));
    }

    [Fact]
    public async Task The_connection_is_closed_before_the_question()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialer = Create(
            new Questions
            {
                ProxyPassword = async _ =>
                {
                    asked.SetResult();
                    await answer.Task;
                    return await Questions.TypedAsync("mock");
                },
            }
        );
        var dialing = DialAsync(dialer);
        var far = await AcceptAsync();
        _time.Advance(3 * _second);
        await AnswerAsync(far, _wantsLogin);
        await asked.Task.Bounded();
        await ReadAsync(far);
        await CheckClosedAsync(far);

        // The clock stands still for the user, and goes on for the next connection.
        _time.Advance(100 * _second);
        answer.SetResult();
        far = await AcceptAsync();
        Assert.Equal(7 * _second, _dials[^1].Left);
        _time.Advance(7 * _second);
        var e = await FailsAsync(dialing, SshFailure.TimedOut);
        Assert.Equal(10 * _second, e.Limit);
        await ReadAsync(far);
        await CheckClosedAsync(far);
    }

    [Fact]
    public async Task A_second_connection_uses_the_same_password()
    {
        var questions = new Questions { ProxyPasswords = ["mock"] };
        var dialer = Create(questions);
        var first = DialAsync(dialer);
        await AnswerAsync(await AcceptAsync(), _wantsLogin);
        await AnswerAsync(await AcceptAsync(), _ok);
        await SucceedAsync(first);

        var second = DialAsync(dialer);
        var far = await AcceptAsync();
        Assert.Contains(Basic("mock"), await ReadAsync(far), StringComparison.Ordinal);
        await AnswerAsync(far, _ok);
        await SucceedAsync(second);

        Assert.Single(questions.Asked);
    }

    [Fact]
    public async Task At_most_3_passwords_are_asked_for()
    {
        var questions = new Questions { ProxyPasswords = ["a", "b", "c", "d"] };
        var dialer = Create(questions);
        var dialing = DialAsync(dialer);
        for (var i = 0; i <= ProxyDialer.MostAttempts; i++)
        {
            await AnswerAsync(await AcceptAsync(), _wantsLogin);
        }

        await FailsAsync(dialing, SshFailure.ProxyLoginRefused);

        Assert.Equal(ProxyDialer.MostAttempts, questions.Asked.Count);
        Assert.All(questions.Texts.SelectMany(text => text), c => Assert.Equal('\0', c));
    }

    /// <summary>The proxy did not refuse it, so nothing may say so. The challenge must not come back as a new one.</summary>
    [Theory]
    [InlineData(SshProxyKind.Http, "Basic", 1_024, 1_025)]
    [InlineData(SshProxyKind.Http, "Digest realm=a, nonce=b, qop=auth, stale=true", 1_024, 1_025)]
    [InlineData(SshProxyKind.Socks5, null, 255, 256)]
    [InlineData(SshProxyKind.Socks5, null, 255, 0)]
    public async Task A_password_the_proxy_cannot_take_ends_the_login_before_a_connection(
        SshProxyKind kind,
        string? login,
        int longest,
        int length
    )
    {
        var questions = new Questions { ProxyPasswords = [new string('x', length), "mock"] };
        var dialing = DialAsync(Create(questions, kind: kind));
        await AnswerAsync(
            await AcceptAsync(),
            login is null
                ? "\u0005\u0002"
                : $"HTTP/1.1 407 Login\r\nProxy-Authenticate: {login}\r\n\r\n"
        );

        var e = await FailsAsync(dialing, SshFailure.ProxyPasswordUnusable);

        Assert.Equal(longest, e.LongestPassword);
        Assert.Single(questions.Asked);
        Assert.Single(_dials);
        Assert.All(questions.Texts.Single(), c => Assert.Equal('\0', c));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("someone", 1)]
    public async Task Without_a_user_name_or_password_the_login_is_refused(string? user, int asked)
    {
        var questions = new Questions();
        var dialer = Create(questions, user);
        var dialing = DialAsync(dialer);
        await AnswerAsync(await AcceptAsync(), _wantsLogin);

        var e = await FailsAsync(dialing, SshFailure.ProxyLoginRefused);

        Assert.Equal(user, e.Proxy!.User);
        Assert.Equal(asked, questions.Asked.Count);
        Assert.Single(_dials);
    }

    [Theory]
    [InlineData(
        "HTTP/1.1 407 \r\nProxy-Authenticate: NTLM\r\n\r\n",
        SshFailure.ProxyLoginUnsupported,
        407,
        "NTLM"
    )]
    [InlineData("HTTP/1.1 407 \r\n\r\n", SshFailure.ProxyLoginUnsupported, 407, "")]
    [InlineData("HTTP/1.1 403 Forbidden\r\n", SshFailure.ProxyRefused, 403, "Forbidden")]
    [InlineData("HTTP/1.1 301 Moved\r\n", SshFailure.ProxyRefused, 301, "Moved")]
    [InlineData("SSH-2.0-mock\r\n", SshFailure.ProxyNotUnderstood, null, null)]
    public async Task A_failure_has_what_the_proxy_said(
        string answer,
        SshFailure failure,
        int? code,
        string? text
    )
    {
        var questions = new Questions();
        var dialer = Create(questions);
        var dialing = DialAsync(dialer);
        var far = await AcceptAsync();
        await AnswerAsync(far, answer);

        var e = await FailsAsync(dialing, failure);

        Assert.Equal((code, text), (e.ProxyAnswer?.Code, e.ProxyAnswer?.Text));
        Assert.Empty(questions.Asked);
        await ReadAsync(far);
        await CheckClosedAsync(far);
    }

    [Fact]
    public async Task A_proxy_that_hangs_up_has_refused()
    {
        var dialer = Create(new Questions());
        var dialing = DialAsync(dialer);
        (await AcceptAsync()).Dispose();

        var e = await FailsAsync(dialing, SshFailure.ProxyRefused);

        Assert.Null(e.ProxyAnswer);
        Assert.IsType<EndOfStreamException>(e.InnerException);
    }

    [Fact]
    public async Task A_proxy_that_is_not_there_is_named()
    {
        _failure = new SshException(SshFailure.Unreachable, "mock reason");
        var dialer = Create(new Questions());

        var e = await FailsAsync(DialAsync(dialer), SshFailure.ProxyUnreachable);

        Assert.Contains("mock reason", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_host_no_proxy_can_take_connects_to_nothing()
    {
        var dialer = Create(new Questions());

        var e = await Assert.ThrowsAsync<SshException>(() => DialAsync(dialer, "mock host"));

        Assert.Equal(SshFailure.Unreachable, e.Failure);
        Assert.Empty(_dials);
    }

    [Fact]
    public async Task A_cancel_ends_the_wait_for_a_silent_proxy()
    {
        var dialer = Create(new Questions());
        var dialing = DialAsync(dialer);
        var far = await AcceptAsync();
        await ReadAsync(far);

        await _cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dialing.Bounded());
        await CheckClosedAsync(far);
    }

    [Fact]
    public async Task A_cancel_ends_the_question()
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialer = Create(
            new Questions
            {
                ProxyPassword = async _ =>
                {
                    asked.SetResult();
                    await answer.Task;
                    return await Questions.TypedAsync("mock");
                },
            }
        );
        var dialing = DialAsync(dialer);
        await AnswerAsync(await AcceptAsync(), _wantsLogin);
        await asked.Task.Bounded();

        await _cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dialing.Bounded());
        Assert.Single(_dials);
        answer.SetResult();
    }

    private ProxyDialer Create(
        Questions questions,
        string? user = "someone",
        SshProxyKind kind = SshProxyKind.Http
    )
    {
        var dialer = new ProxyDialer(
            new SshProxy(kind, "mock-proxy", 3128, user),
            this,
            new LoginQuestions(questions, _timer),
            _timer,
            new TlsClient(),
            _log
        );
        _made.Add(dialer);
        return dialer;
    }

    private Task<Dialed> DialAsync(ProxyDialer dialer, string host = "mock.example") =>
        dialer.DialAsync(host, 22, _timer.Left, _timer.Token);

    private async Task<Dialed> SucceedAsync(Task<Dialed> dialing)
    {
        var dialed = await dialing.Bounded();
        _made.Add(dialed.Stream);
        return dialed;
    }

    private Task<DuplexStream> AcceptAsync() =>
        _dialed.Reader.ReadAsync(CancellationToken.None).AsTask().Bounded();

    private static Task AnswerAsync(DuplexStream far, string answer) =>
        far.WriteAsync(Encoding.ASCII.GetBytes(answer), CancellationToken.None).AsTask().Bounded();

    /// <summary>Reads one request.</summary>
    private static async Task<string> ReadAsync(DuplexStream far)
    {
        var buffer = new byte[4_096];
        var count = await far.ReadAsync(buffer, CancellationToken.None).AsTask().Bounded();
        return Encoding.ASCII.GetString(buffer, 0, count);
    }

    private static async Task CheckClosedAsync(DuplexStream far) =>
        Assert.Empty(await ReadAsync(far));

    private static string Basic(string password) =>
        "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("someone:" + password)) + "\r\n";

    private static async Task<SshException> FailsAsync(Task<Dialed> dialing, SshFailure failure)
    {
        var e = await Assert.ThrowsAsync<SshException>(() => dialing.Bounded());
        Assert.True(e.Failure == failure, e.ToString());
        Assert.Equal("mock-proxy", e.Proxy?.Host);
        return e;
    }
}
