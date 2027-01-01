using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user reads about a proxy.</summary>
public sealed class ProxyTextsTests : IDisposable
{
    private static readonly SshProxy _http = new(SshProxyKind.Http, "mock-proxy", 3128, "m\u202ee");
    private static readonly SshProxy _socks = new(SshProxyKind.Socks5, "mock", 1080);

    private static readonly SshProxy _https = new(SshProxyKind.Https, "mock", 443, "me");

    private readonly Services _services = new();
    private readonly FakeMainView _view = new();
    private readonly MainController _controller;

    public ProxyTextsTests() => _controller = new MainController(_view, _services.App);

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    private FakeSessionView Tab => _view.Sessions[^1];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void The_question_names_the_proxy_and_says_who_can_read_the_password(int attempt)
    {
        var form = ProxyTexts.Form(
            new ProxyPasswordQuestion(_http, SshProxyLogin.Password, attempt)
        );

        Assert.Contains("http://mock", form.Title, StringComparison.Ordinal);
        Assert.DoesNotContain('\u202e', form.Title + form.Text);
        Assert.Contains("of the user me", form.Text!, StringComparison.Ordinal);
        Assert.Contains("not the password of the SSH host", form.Text!, StringComparison.Ordinal);
        Assert.Equal(
            attempt > 1,
            form.Text!.StartsWith("The proxy did not", StringComparison.Ordinal)
        );
        Assert.Contains("without encryption", form.Hint!, StringComparison.Ordinal);
        Assert.True(Assert.Single(form.Fields).Secret);
    }

    [Fact]
    public void Over_TLS_the_question_does_not_say_that_others_can_read_the_password()
    {
        var form = ProxyTexts.Form(new ProxyPasswordQuestion(_https, SshProxyLogin.Password, 1));

        Assert.DoesNotContain("without encryption", form.Hint!, StringComparison.Ordinal);
        Assert.Contains("is encrypted", form.Hint!, StringComparison.Ordinal);
        Assert.EndsWith("gets the password itself.", form.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Over_TLS_the_question_says_when_the_proxy_gets_only_a_digest()
    {
        var form = ProxyTexts.Form(new ProxyPasswordQuestion(_https, SshProxyLogin.Digest, 1));

        Assert.Contains("is encrypted", form.Hint!, StringComparison.Ordinal);
        Assert.Contains("gets only a digest", form.Hint!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "without encryption")]
    [InlineData(false, "is encrypted")]
    public void The_question_says_when_an_offered_digest_cannot_be_used(bool isHttp, string hint)
    {
        var form = ProxyTexts.Form(
            new(isHttp ? _http : _https, SshProxyLogin.PasswordBesideDigest, 1)
        );

        var first = form.Text!.Split('\n')[0];
        Assert.Contains("that QPortico cannot use", first, StringComparison.Ordinal);
        Assert.Equal(isHttp, first.Contains("on the network", StringComparison.Ordinal));
        Assert.Contains(hint, form.Hint!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "not encrypted")]
    [InlineData(false, "is encrypted")]
    public void The_question_says_when_the_digest_is_of_another_kind(bool isHttp, string hint)
    {
        var form = ProxyTexts.Form(new(isHttp ? _http : _https, SshProxyLogin.OtherDigest, 2));

        var lines = form.Text!.Split('\n');
        Assert.StartsWith("The proxy did not accept", lines[0], StringComparison.Ordinal);
        Assert.Contains("another kind of digest", lines[1], StringComparison.Ordinal);
        Assert.Equal(isHttp, lines[1].Contains("on the network", StringComparison.Ordinal));
        Assert.Contains(hint, form.Hint!, StringComparison.Ordinal);
        Assert.Contains("digest", form.Hint!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_question_says_when_only_a_digest_goes_out()
    {
        var form = ProxyTexts.Form(new ProxyPasswordQuestion(_http, SshProxyLogin.Digest, 1));

        Assert.StartsWith("The password itself does not go", form.Hint!, StringComparison.Ordinal);
        Assert.Contains("guess a weak password", form.Hint!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "without encryption")]
    [InlineData(false, "is encrypted")]
    public void The_question_says_when_the_proxy_wants_more_than_before(bool isHttp, string hint)
    {
        var form = ProxyTexts.Form(
            new(isHttp ? _http : _https, SshProxyLogin.PasswordAfterDigest, 2)
        );

        var lines = form.Text!.Split('\n');
        Assert.StartsWith("The proxy did not accept", lines[0], StringComparison.Ordinal);
        Assert.Contains("Now it wants the password itself", lines[1], StringComparison.Ordinal);
        // Behind an accepted certificate only the proxy can cause it.
        Assert.Equal(isHttp, lines[1].Contains("on the network", StringComparison.Ordinal));
        Assert.Contains("of the user me", lines[2], StringComparison.Ordinal);
        Assert.Contains(hint, form.Hint!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SshProxyCertificateProblem.UnknownAuthority, "trusted ones of this computer")]
    [InlineData(SshProxyCertificateProblem.OtherName, "Someone may be posing as the proxy")]
    [InlineData(SshProxyCertificateProblem.NoName, "for a new certificate")]
    [InlineData(SshProxyCertificateProblem.OutsideValidity, "expired")]
    [InlineData(SshProxyCertificateProblem.Other, "another fault")]
    public void A_refused_certificate_is_explained(
        SshProxyCertificateProblem problem,
        string expected
    )
    {
        var reason = new SshException(SshFailure.ProxyCertificateRefused, "detail")
        {
            Proxy = _https,
            ProxyCertificate = [problem],
        };

        var text = ProxyTexts.Failure(reason, "mock")!;

        Assert.Contains(
            "certificate of the proxy https://mock:443",
            text,
            StringComparison.Ordinal
        );
        Assert.Contains(expected, Assert.Single(text.Split('\n')[1..]), StringComparison.Ordinal);
    }

    /// <summary>With another name the system does not say what else is wrong, in the log neither.</summary>
    [Fact]
    public void Another_fault_beside_a_wrong_name_does_not_point_to_the_log()
    {
        var reason = new SshException(SshFailure.ProxyCertificateRefused, "detail")
        {
            Proxy = _https,
            ProxyCertificate =
            [
                SshProxyCertificateProblem.OtherName,
                SshProxyCertificateProblem.Other,
            ],
        };

        var text = ProxyTexts.Failure(reason, "mock")!;

        Assert.EndsWith(
            "The system does not say what. Ask the administrator of the proxy.",
            text,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("Show Log", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_password_goes_to_the_login()
    {
        string? given = null;
        _services.Ssh.Login = async (questions, cancel) =>
        {
            using var password = await questions.ProxyPasswordAsync(
                _http,
                SshProxyLogin.Password,
                1,
                cancel
            );
            given = password!.Span.ToString();
        };
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);
        Assert.StartsWith("Password for the proxy", Tab.Question!.Title, StringComparison.Ordinal);

        Tab.Answer("mock");
        _services.Ui.RunUntil(() => given is not null);

        Assert.Equal("mock", given);
    }

    [Fact]
    public void A_question_that_is_declined_ends_the_attempt()
    {
        var isCanceled = false;
        _services.Ssh.Login = async (questions, cancel) =>
        {
            try
            {
                using var password = await questions.ProxyPasswordAsync(
                    _http,
                    SshProxyLogin.Password,
                    1,
                    cancel
                );
            }
            catch (OperationCanceledException)
            {
                isCanceled = true;
                throw;
            }
        };
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Tab.Answer(null);

        _services.Ui.RunUntil(() => isCanceled);
    }

    public static TheoryData<SshFailure, bool, int, string, string> Failures =>
        new()
        {
            { SshFailure.TimedOut, true, -1, "", "did not answer within 15 s. Check its kind" },
            { SshFailure.ProxyRefused, true, 403, "No\u001b[2J", "Its answer: 403 No" },
            { SshFailure.ProxyRefused, true, 2, "", "Its answer: 2" },
            { SshFailure.ProxyRefused, true, -1, "", "without an answer" },
            { SshFailure.ProxyRefused, false, 2, "", "rules do not allow" },
            { SshFailure.ProxyRefused, false, 3, "", "cannot reach the host" },
            { SshFailure.ProxyRefused, false, 4, "", "cannot reach the host" },
            { SshFailure.ProxyRefused, false, 5, "", "Check the port of the host" },
            { SshFailure.ProxyRefused, false, 1, "", "Its answer: 1" },
            { SshFailure.ProxyLoginRefused, true, -1, "", "did not accept the login" },
            { SshFailure.ProxyLoginRefused, false, -1, "", "Enter a user name for the proxy" },
            { SshFailure.ProxyNotProven, true, -1, "", "It may be a false one" },
            { SshFailure.ProxyPasswordUnusable, false, -1, "", "at most 255 bytes" },
            { SshFailure.ProxyLoginUnsupported, true, 407, "NTLM\n", "have: NTLM" },
            { SshFailure.ProxyLoginUnsupported, false, 255, "", "takes only a login" },
        };

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_failure_says_what_the_proxy_answered(
        SshFailure failure,
        bool isHttp,
        int code,
        string answer,
        string expected
    )
    {
        _services.Ssh.Login = (_, _) =>
            throw new SshException(failure, "detail")
            {
                Proxy = isHttp ? _http : _socks,
                Limit = TimeSpan.FromSeconds(15),
                LongestPassword = 255,
                ProxyAnswer = code < 0 ? null : new SshProxyAnswer(code, answer),
            };
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);

        var text = Tab.Message!.Text;
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Contains(
            isHttp ? "http://mock" : "socks5://mock:1080",
            text,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(text, c => char.IsControl(c) || c == '\u202e');
    }
}
