using System.Text;
using QPortico.Core.Security;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Proxy;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Proxy;

public sealed class HttpProxyTests
{
    private const string _ok = "HTTP/1.1 200 OK\r\n\r\n";

    [Theory]
    [InlineData("mock.example", "mock.example:2022")]
    [InlineData("2001:db8::1", "[2001:db8::1]:2022")]
    public async Task The_request_names_the_host(string host, string authority)
    {
        using var talk = Answer(_ok);

        var reply = await AskAsync(talk, host: host);

        Assert.Equal(ProxyResult.Connected, reply.Result);
        await talk.CheckNothingLostAsync();
        Assert.Equal(
            $"CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\n\r\n",
            await talk.SentTextAsync()
        );
    }

    /// <summary>The first case is the example of RFC 7617 Sec 2.</summary>
    [Theory]
    [InlineData("Aladdin", "open sesame", "QWxhZGRpbjpvcGVuIHNlc2FtZQ==")]
    [InlineData("test", "123\u00a3", "dGVzdDoxMjPCow==")]
    [InlineData("a", "", "YTo=")]
    public async Task A_password_goes_with_the_request(string user, string text, string encoded)
    {
        using var talk = Answer(_ok);
        using var password = new SecretText(text);

        await AskAsync(talk, user, password);

        Assert.Equal(
            "CONNECT mock.example:2022 HTTP/1.1\r\nHost: mock.example:2022\r\n"
                + $"Proxy-Authorization: Basic {encoded}\r\n\r\n",
            await talk.SentTextAsync()
        );
    }

    [Fact]
    public async Task The_request_with_a_password_is_cleared()
    {
        using var talk = Answer(_ok);
        using var password = new SecretText("mock-password");
        using var watch = new SecretWatch();

        await AskAsync(talk, "someone", password);

        Assert.NotEmpty(watch.Made);
        Assert.False(watch.HoldsAnything);
    }

    [Fact]
    public async Task A_password_has_at_most_1024_bytes()
    {
        using var talk = Answer(_ok);
        using var longest = new SecretText(new string('a', HttpProxy.LongestPassword));
        using var longer = new SecretText(
            new string('a', HttpProxy.LongestPassword - 1) + "\u00fc"
        );

        await Assert.ThrowsAsync<ArgumentException>(() => AskAsync(talk, "a", longer));
        Assert.Equal(ProxyResult.Connected, (await AskAsync(talk, "a", longest)).Result);
        Assert.Single((await talk.SentTextAsync()).Split("CONNECT ")[1..]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task Nothing_behind_the_answer_is_lost(int chunk)
    {
        using var talk = new Talk(
            "HTTP/1.0 200\r\nContent-Length: 14\r\nTransfer-Encoding: chunked\r\n\r\n"u8.ToArray(),
            chunk
        );

        Assert.Equal(ProxyResult.Connected, (await AskAsync(talk)).Result);
        await talk.CheckNothingLostAsync();
    }

    [Theory]
    [InlineData("HTTP/1.1 299 \n\n")]
    [InlineData(
        "HTTP/1.1 100 Continue\r\nX: y\r\n\r\nHTTP/1.1 103 Hints\r\n\r\nHTTP/1.1 200 OK\r\n\r\n"
    )]
    public async Task Other_forms_of_success_are_taken(string answer)
    {
        using var talk = Answer(answer);

        Assert.Equal(ProxyResult.Connected, (await AskAsync(talk)).Result);
        await talk.CheckNothingLostAsync();
    }

    [Theory]
    [InlineData("HTTP/1.1 302 Found", 302, "Found")]
    [InlineData("HTTP/1.1 403 Not \u001b[2Jhere", 403, "Not \uFFFD[2Jhere")]
    [InlineData("HTTP/1.1 502", 502, "")]
    [InlineData("HTTP/1.1 101 Switching", 101, "Switching")]
    [InlineData("HTTP/1.1 999 ?", 999, "?")]
    [InlineData("HTTP/1.1 000 ?", 0, "?")]
    public async Task Any_other_status_is_a_refusal(string line, int code, string text)
    {
        // The status alone decides: neither the other lines nor a body are read.
        using var talk = new Talk(Encoding.Latin1.GetBytes(line + "\r\n"), closes: true);

        Assert.Equal(new ProxyReply(ProxyResult.Refused, code, text), await AskAsync(talk));
    }

    [Fact]
    public async Task The_text_of_a_refusal_is_cut()
    {
        using var talk = Answer($"HTTP/1.1 500 {new string('x', 1_000)}\r\n");

        Assert.InRange((await AskAsync(talk)).Text.Length, 1, HttpProxy.LongestText);
    }

    [Theory]
    [InlineData("Proxy-Authenticate: Basic realm=\"x\"\r\n", true, "")]
    [InlineData("proxy-authenticate:NTLM\r\nPROXY-AUTHENTICATE: basic\r\n", true, "")]
    [InlineData(
        "Proxy-Authenticate: NTLM, Negotiate\r\nProxy-Authenticate: ntlm\r\n",
        false,
        "NTLM, Negotiate"
    )]
    [InlineData("WWW-Authenticate: Basic\r\n", false, "")]
    [InlineData("", false, "")]
    public async Task A_wanted_login_is_one_we_have_or_not(
        string lines,
        bool isOurs,
        string offered
    )
    {
        using var talk = Answer($"HTTP/1.1 407 Login\r\n{lines}\r\n");

        var reply = await AskAsync(talk);

        Assert.Equal(407, reply.Code);
        Assert.Equal(
            isOurs ? ProxyResult.WantsPassword : ProxyResult.WantsOtherLogin,
            reply.Result
        );
        if (!isOurs)
        {
            Assert.Equal(offered, reply.Text);
        }
    }

    /// <summary>A line that begins with a blank goes on with the one before (RFC 9112 Sec 5.2).</summary>
    [Theory]
    [InlineData("Digest realm=\"a\", nonce=b,\r\n qop=auth,\r\n\t algorithm=SHA-256", "a")]
    [InlineData("Digest realm=\"a\r\n   b\", nonce=b, qop=auth, algorithm=SHA-256", "a b")]
    [InlineData("\r\n Digest realm=a, nonce=b, qop=auth,\r\n \r\n algorithm=SHA-256", "a")]
    public async Task A_folded_line_is_one_line(string login, string realm)
    {
        using var talk = Answer(
            $"HTTP/1.1 407 Login\r\nProxy-Authenticate: {login}\r\nProxy-Authenticate: Basic\r\n\r\n"
        );

        var reply = await AskAsync(talk);

        Assert.Equal((DigestHash.Sha256, realm), (reply.Digest?.Hash, reply.Digest?.Realm));
        Assert.False(reply.HasUnusableDigest);
    }

    [Theory]
    [InlineData(" Proxy-Authenticate: Basic\r\n")]
    [InlineData("X: y\r\n Proxy-Authenticate: Basic\r\n")]
    public async Task A_folded_line_is_no_header_of_its_own(string lines)
    {
        using var talk = Answer($"HTTP/1.1 407 Login\r\n{lines}\r\n");

        Assert.Equal(ProxyResult.WantsOtherLogin, (await AskAsync(talk)).Result);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task A_folded_line_is_as_long_as_another_one(int more, bool passes)
    {
        const string start = "X: y";
        // The fold itself counts as one blank.
        var rest = new string('x', ProxyStream.LongestLine - start.Length - 1 + more);
        using var talk = Answer(
            $"HTTP/1.1 200 OK\r\n{start}\r\n {rest[..100]}\r\n {rest[101..]}\r\n\r\n"
        );

        await CheckAsync(talk, passes);
    }

    [Theory]
    [InlineData("Digest realm=a, nonce=b", true)]
    [InlineData("digest realm=a, nonce=b, qop=auth, algorithm=mock", true)]
    [InlineData("Digest realm=\"a", true)]
    [InlineData("NTLM", false)]
    [InlineData("NTLM\r\nProxy-Authenticate : Digest realm=a, nonce=b, qop=auth", true)]
    [InlineData("NTLM\r\nproxy-authenticate\r\n\t: Digest realm=a, nonce=b, qop=auth", true)]
    [InlineData("NTLM\r\nProxy-Authenticate : NTLM", false)]
    [InlineData("NTLM\r\nProxy-Authenticate-X: Digest realm=a", false)]
    [InlineData("Basic realm=\"a, Digest realm=a, nonce=b, qop=auth", true)]
    public async Task A_digest_that_cannot_be_used_is_noted(string login, bool isDigest)
    {
        using var talk = Answer(
            $"HTTP/1.1 407 Login\r\nProxy-Authenticate: Basic\r\nProxy-Authenticate: {login}\r\n\r\n"
        );

        var reply = await AskAsync(talk);

        Assert.Equal(ProxyResult.WantsPassword, reply.Result);
        Assert.Null(reply.Digest);
        Assert.Equal(isDigest, reply.HasUnusableDigest);
    }

    [Fact]
    public async Task At_most_8_logins_are_named()
    {
        var names = string.Join(',', Enumerable.Range(0, 20).Select(i => $"Mock{i}"));
        using var talk = Answer($"HTTP/1.1 407 Login\r\nProxy-Authenticate: {names}\r\n\r\n");

        Assert.Equal(HttpChallenges.Most, (await AskAsync(talk)).Text.Split(", ").Length);
    }

    [Theory]
    [InlineData("SSH-2.0-mock_host_1\r\n")]
    [InlineData("HTTP/2.0 200 OK\r\n\r\n")]
    [InlineData("HTTP/1.x 200 OK\r\n\r\n")]
    [InlineData("http/1.1 200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1  200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1x200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 20\r\n\r\n")]
    [InlineData("HTTP/1.1 2000 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 +20 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 \u00b200 OK\r\n\r\n")]
    [InlineData("HTTP/1.1 200 O\rK\r\n\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nX: \0\r\n\r\n")]
    [InlineData("\r\nHTTP/1.1 200 OK\r\n\r\n")]
    public async Task What_is_no_answer_of_HTTP_fails(string answer)
    {
        using var talk = Answer(answer);

        await Assert.ThrowsAsync<ProtocolException>(() => AskAsync(talk));
    }

    [Theory]
    [InlineData("")]
    [InlineData("HTTP/1.1 200 OK")]
    [InlineData("HTTP/1.1 200 OK\r\n")]
    [InlineData("HTTP/1.1 200 OK\r\nX: y\r\n")]
    [InlineData("HTTP/1.1 100 Continue\r\n\r\n")]
    public async Task An_answer_that_ends_early_fails(string answer)
    {
        using var talk = new Talk(Encoding.Latin1.GetBytes(answer), closes: true);

        await Assert.ThrowsAsync<EndOfStreamException>(() => AskAsync(talk));
    }

    /// <summary>The proxy closes before it has read the request.</summary>
    [Fact]
    public async Task An_answer_before_the_request_counts()
    {
        using var talk = new Talk("HTTP/1.1 503 Busy\r\n\r\n"u8.ToArray(), closes: true);

        Assert.Equal(new ProxyReply(ProxyResult.Refused, 503, "Busy"), await AskAsync(talk));
    }

    [Theory]
    [InlineData(ProxyStream.LongestLine, true)]
    [InlineData(ProxyStream.LongestLine + 1, false)]
    public async Task A_line_is_bounded(int length, bool passes)
    {
        using var talk = Answer($"HTTP/1.1 200 OK\r\n{new string('x', length - 1)}\r\n\r\n");

        await CheckAsync(talk, passes);
    }

    [Theory]
    [InlineData(HttpProxy.MostLines, true)]
    [InlineData(HttpProxy.MostLines + 1, false)]
    [InlineData(HttpProxy.MostLines, true, " y\r\n")]
    [InlineData(HttpProxy.MostLines + 1, false, " y\r\n")]
    public async Task The_lines_are_bounded(int count, bool passes, string line = "x: y\r\n")
    {
        var lines = string.Concat(Enumerable.Repeat(line, count - 1).Prepend("x: y\r\n"));
        using var talk = Answer($"HTTP/1.1 200 OK\r\n{lines}\r\n");

        await CheckAsync(talk, passes);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_lines_of_all_answers_count_together(int more, bool passes)
    {
        const int first = 60;
        var start = string.Concat(Enumerable.Repeat("x: y\r\n", first));
        var rest = string.Concat(Enumerable.Repeat("x: y\r\n", HttpProxy.MostLines - first + more));
        using var talk = Answer($"HTTP/1.1 100 \r\n{start}\r\nHTTP/1.1 200 OK\r\n{rest}\r\n");

        await CheckAsync(talk, passes);
    }

    /// <summary>A proxy could go on with interim answers for ever.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task All_answers_together_are_bounded(int more, bool passes)
    {
        const string interim = "HTTP/1.1 100 \r\n\r\n";
        const string last = "HTTP/1.1 200 ";
        var start = string.Concat(
            Enumerable.Repeat(interim, (ProxyStream.MostBytes - 1_000) / interim.Length)
        );
        var fill = ProxyStream.MostBytes - start.Length - last.Length - 4 + more;
        using var talk = Answer($"{start}{last}{new string('x', fill)}\r\n\r\n");

        await CheckAsync(talk, passes);
    }

    private static async Task CheckAsync(Talk talk, bool passes)
    {
        if (passes)
        {
            Assert.Equal(ProxyResult.Connected, (await AskAsync(talk)).Result);
            await talk.CheckNothingLostAsync();
        }
        else
        {
            await Assert.ThrowsAsync<ProtocolException>(() => AskAsync(talk));
        }
    }

    private static Talk Answer(string text) => new(Encoding.Latin1.GetBytes(text));

    private static Task<ProxyReply> AskAsync(
        Talk talk,
        string? user = null,
        SecretText? password = null,
        string host = "mock.example"
    ) =>
        HttpProxy
            .ConnectAsync(talk.Stream, ProxyDestination.Of(host, 2_022), user, password)
            .Bounded();
}
