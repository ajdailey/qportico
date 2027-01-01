using System.Text;
using QPortico.Core.Security;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Proxy;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Proxy;

/// <summary>Logins with a digest of the password (RFC 7616).</summary>
public sealed class HttpDigestTests
{
    private const string _nonce = "bm9uY2U=";
    private const string _clientNonce = "0123456789abcdef";
    private const string _realm = "mock \\\"realm\\\\";
    private const string _password = "mock-pass \"\\";

    /// <summary>The proof for SHA-256, made with Python.</summary>
    private const string _proof =
        "5b5e71edd4aa08210ad020edd98977cbdb2aa6bc44baf15c87a7acf59d88baac";
    private const string _sha256 =
        "Digest realm=\""
        + _realm
        + "\", nonce=\""
        + _nonce
        + "\", qop=\"auth\", algorithm=SHA-256";

    /// <summary>RFC 7616 Sec 3.9.1.</summary>
    [Theory]
    [InlineData("MD5", "8ca523f5e9506fed4657c9700eebdbec")]
    [InlineData("SHA-256", "753927fa0e85d155564e2e272a28d1802ca10daf4496794697cf8db5856cb6c1")]
    public void The_first_example_of_the_RFC_comes_out(string algorithm, string response)
    {
        const string nonce = "7ypf/xlj9XXwfDPEoM4URrv/xwf94BcCAzFZH4GiTo0v";
        const string clientNonce = "f2/wE4q74E6zIJEtWaHKaf5wv/H5QzzpXusqGemxURZJ";
        const string opaque = "FQhe/qaU925kfnzjCev0ciny7QMkPqMAFRtzCUYo5tdS";
        var login = Login(
            $"Digest realm=\"http-auth@example.org\", qop=\"auth, auth-int\", algorithm={algorithm}, "
                + $"nonce=\"{nonce}\", opaque=\"{opaque}\"",
            clientNonce
        );

        Assert.Equal(
            "Digest username=\"Mufasa\", realm=\"http-auth@example.org\", "
                + $"nonce=\"{nonce}\", uri=\"/dir/index.html\", cnonce=\"{clientNonce}\", nc=00000001, "
                + $"qop=auth, algorithm={algorithm}, opaque=\"{opaque}\", response=\"{response}\"",
            Header(login, "Mufasa", "Circle of Life", "GET", "/dir/index.html")
        );
    }

    /// <summary>
    /// RFC 7616 Sec 3.9.2. The RFC prints the values of a SHA-512 cut to 256 bits; these are of SHA-512/256, which
    /// the text demands, and were made with Python.
    /// </summary>
    [Theory]
    [InlineData(
        ", userhash=TRUE",
        "username=\"793263caabb707a56211940d90411ea4a575adeccb7e360aeb624ed06ece9b0b\""
    )]
    [InlineData("", "username*=UTF-8''J%C3%A4s%C3%B8n%20Doe")]
    public void The_second_example_comes_out_with_the_hash_it_names(string more, string user)
    {
        var login = Login(
            "Digest realm=\"api@example.org\", qop=\"auth\", algorithm=SHA-512-256, charset=UTF-8, "
                + $"nonce=\"5TsQWLVdgBdmrQ0XsxbDODV+57QdFR34I9HAbC/RVvkK\"{more}",
            "NTg6RKcb9boFIAS3KrFK9BGeh+iDa/sm6jUMp2wds69v"
        );

        var header = Header(login, "J\u00e4s\u00f8n Doe", "Secret, or not?", "GET", "/doe.json");

        Assert.StartsWith($"Digest {user}, realm=", header, StringComparison.Ordinal);
        Assert.Equal(
            more.Length > 0,
            header.Contains(", userhash=true, ", StringComparison.Ordinal)
        );
        Assert.EndsWith(
            "response=\"3798d4131c277846293534c3edc11bd8a5e4cdcbff78b05db9d95eeb1cec68a5\"",
            header,
            StringComparison.Ordinal
        );
    }

    /// <summary>Made with Python; the second is for the second request.</summary>
    [Theory]
    [InlineData("MD5", "14183f941e67652dd4f365d4f0bfb9cf", "444dd87ab636876922275be42eae54ed")]
    [InlineData("md5-sess", "9f49a4786bbed18d885cdc3e0d448116", "96451e860eb949abb4281dacd6ef5728")]
    [InlineData(
        "\"SHA-256\"",
        "ba0e378fdec5b4ec9554915f29553432e11dce03b1c6a5f1443f15d194cd0466",
        "d31031c0e654b064cd2a3de2ed8f54f8aed2de64ed7fd5c9be7d1bbe3faf1d68"
    )]
    [InlineData(
        "SHA-256-sess",
        "b8605be128557ca0856279cbd4bf30ff3adf32e8fa27e21b6a54d40703be23e6",
        "bea346ffa824855b1cb33ec6a7bf105ab9fd7d0d9e26ffbd0c31e8755b30d8d5"
    )]
    [InlineData(
        "SHA-512-256-sess",
        "6494c10143bbb6003bdf218ef68fbeb528059445291a446a4c97faa00b254a8c",
        "64464e851975549e3a52a33431b3dba6d164d726f571e3e089de50ae42e918a9"
    )]
    public async Task Each_request_has_its_own_number(string algorithm, string first, string second)
    {
        var login = Login(
            $"Digest realm=\"{_realm}\", nonce=\"{_nonce}\", qop=auth, algorithm={algorithm}"
        );
        foreach (var (count, response) in new[] { (1, first), (2, second) })
        {
            var (reply, sent) = await AskAsync("HTTP/1.1 200 OK\r\n\r\n", login);

            Assert.Equal(ProxyResult.Connected, reply.Result);
            Assert.Equal(
                "CONNECT mock.example:2022 HTTP/1.1\r\nHost: mock.example:2022\r\nProxy-Authorization: Digest "
                    + $"username=\"me\", realm=\"{_realm}\", nonce=\"{_nonce}\", uri=\"mock.example:2022\", "
                    + $"cnonce=\"{_clientNonce}\", nc=0000000{count}, qop=auth, algorithm={algorithm.Trim('"')}, "
                    + $"response=\"{response}\"\r\n\r\n",
                sent
            );
        }
    }

    [Fact]
    public void Our_number_is_another_one_for_each_challenge()
    {
        var challenge = Best(_sha256)!;

        var numbers = Enumerable
            .Range(0, 20)
            .Select(_ => new DigestLogin(challenge).ClientNonce)
            .ToList();

        Assert.Equal(20, numbers.Distinct().Count());
        Assert.All(numbers, each => Assert.Equal(32, each.Length));
    }

    /// <summary>The bytes of the proxy go back as they came, whatever they mean.</summary>
    [Fact]
    public void Other_bytes_than_ASCII_are_kept()
    {
        var login = Login("Digest realm=\"\u00c3\u00a4\u00ff\", nonce=\"\u0080\", qop=auth");

        var header = Header(login, "m\"\\e", "mock", "GET", "/");

        Assert.Contains(
            "realm=\"\u00c3\u00a4\u00ff\", nonce=\"\u0080\"",
            header,
            StringComparison.Ordinal
        );
        Assert.Contains("username=\"m\\\"\\\\e\"", header, StringComparison.Ordinal);
        Assert.DoesNotContain("algorithm", header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_comes_from_the_password_is_cleared()
    {
        var login = Login(_sha256.Replace("256", "256-sess", StringComparison.Ordinal));
        using var watch = new SecretWatch();

        await AskAsync("HTTP/1.1 200 OK\r\nProxy-Authentication-Info: qop=auth\r\n\r\n", login);

        Assert.True(watch.Made.Count > 5);
        Assert.False(watch.HoldsAnything);
    }

    [Theory]
    [InlineData("Basic, " + _sha256, "SHA-256")]
    [InlineData("Digest realm=a, nonce=b, qop=auth, " + _sha256, "SHA-256")]
    [InlineData(
        "Digest realm=a, nonce=b, qop=auth, algorithm=SHA-512-256, Digest realm=a, nonce=b, qop=auth",
        "SHA-512-256"
    )]
    [InlineData("Digest realm=a, nonce=b, qop=\"x ,\tAUTH\"", null)]
    public void The_best_digest_is_taken(string offered, string? algorithm)
    {
        var best = Best(offered);

        Assert.NotNull(best);
        Assert.Equal(algorithm, best.Algorithm);
    }

    /// <summary>A system in FIPS mode has no MD5.</summary>
    [Fact]
    public void A_hash_the_computer_does_not_have_counts_as_not_offered()
    {
        var offered = HttpChallenges.Read("Digest realm=a, nonce=b, qop=auth");

        Assert.Null(DigestChallenge.BestOf(offered, hash => hash != DigestHash.Md5));
        Assert.NotNull(DigestChallenge.BestOf(offered));
    }

    [Theory]
    [InlineData("nonce=b, qop=auth")]
    [InlineData("realm=a, qop=auth")]
    [InlineData("realm=a, nonce=\"\", qop=auth")]
    // Without it, our random number would not go in.
    [InlineData("realm=a, nonce=b")]
    [InlineData("realm=a, nonce=b, qop=auth-int")]
    [InlineData("realm=a, nonce=b, qop=auth, algorithm=SHA-1")]
    [InlineData("realm=a, nonce=b, qop=auth, algorithm=")]
    [InlineData("realm=a, nonce=b, qop=auth, algorithm=-sess")]
    [InlineData("realm=a, nonce=b, qop=auth, algorithm=MD5-sess-sess")]
    [InlineData("realm=a, nonce=b, qop=auth, NONCE=c")]
    [InlineData("realm=a, nonce=b, qop=auth, x=y z")]
    [InlineData("realm=a, nonce=b, qop=auth, x=\"y\"z")]
    [InlineData("realm=a, nonce=b, qop=auth, x=\"y")]
    [InlineData("realm=a, nonce=b, qop=auth, x=\"y\\")]
    [InlineData("realm=\"a\u001b\", nonce=b, qop=auth")]
    [InlineData("realm=\"a\u007f\", nonce=b, qop=auth")]
    public async Task A_challenge_we_cannot_use_leaves_the_other_logins(string parameters)
    {
        Assert.Null(Best($"Digest {parameters}"));

        var (reply, _) = await AskAsync(Wants($"Digest {parameters}", "Basic realm=x"));

        Assert.Equal(ProxyResult.WantsPassword, reply.Result);
        Assert.Null(reply.Digest);
        (reply, _) = await AskAsync(Wants($"Digest {parameters}"));
        Assert.Equal((ProxyResult.WantsOtherLogin, "Digest"), (reply.Result, reply.Text));
    }

    [Theory]
    [InlineData(HttpChallenges.LongestValue, 0, true)]
    [InlineData(HttpChallenges.LongestValue + 1, 0, false)]
    [InlineData(1, HttpChallenges.MostParameters - 3, true)]
    [InlineData(1, HttpChallenges.MostParameters - 2, false)]
    public void A_challenge_is_bounded(int length, int more, bool passes)
    {
        var others = string.Concat(Enumerable.Range(0, more).Select(i => $", x{i}=y"));

        var best = Best($"Digest realm=a, nonce=\"{new string('n', length)}\", qop=auth{others}");

        Assert.Equal(passes, best is not null);
    }

    [Theory]
    [InlineData(HttpChallenges.LongestName, true)]
    [InlineData(HttpChallenges.LongestName + 1, false)]
    public void The_name_of_a_parameter_is_bounded(int length, bool passes)
    {
        var best = Best($"Digest realm=a, nonce=b, qop=auth, {new string('x', length)}=y");

        Assert.Equal(passes, best is not null);
    }

    [Theory]
    [InlineData(
        "rspauth=\"" + _proof + "\", cnonce=\"" + _clientNonce + "\", nc=00000001, qop=auth"
    )]
    [InlineData("rspauth=\"" + _proof + "\"")]
    [InlineData("nextnonce=\"mock\"")]
    public async Task A_proof_that_is_right_is_taken(string proof)
    {
        var (reply, _) = await AskAsync(Info(proof), Login(_sha256));

        Assert.Equal(ProxyResult.Connected, reply.Result);
        (reply, _) = await AskAsync(
            Info(proof.Replace(_proof, _proof.ToUpperInvariant(), StringComparison.Ordinal)),
            Login(_sha256)
        );
        Assert.Equal(ProxyResult.Connected, reply.Result);
    }

    [Theory]
    [InlineData("rspauth=\"\"")]
    [InlineData("rspauth=\"5b5e\"")]
    [InlineData("rspauth=\"6b5e71edd4aa08210ad020edd98977cbdb2aa6bc44baf15c87a7acf59d88baac\"")]
    // The answer of the client, sent back to it.
    [InlineData("rspauth=\"ba0e378fdec5b4ec9554915f29553432e11dce03b1c6a5f1443f15d194cd0466\"")]
    [InlineData("rspauth=\"" + _proof + "\", nc=00000002")]
    [InlineData("rspauth=\"" + _proof + "\", cnonce=\"mock\"")]
    [InlineData("rspauth=\"" + _proof + "\", qop=auth-int")]
    [InlineData("rspauth=\"" + _proof + "\", rspauth=x")]
    [InlineData("rspauth")]
    [InlineData("nextnonce=c; RSPAUTH=\"" + _proof + "\"")]
    public async Task A_wrong_proof_ends_the_connection(string proof)
    {
        await Assert.ThrowsAsync<ProxyProofException>(() => AskAsync(Info(proof), Login(_sha256)));

        // Nobody asked for one.
        var (reply, _) = await AskAsync(Info(proof));
        Assert.Equal(ProxyResult.Connected, reply.Result);
    }

    /// <summary>A proxy can leave the line out, so one without a proof in it takes nothing away.</summary>
    [Theory]
    [InlineData("nextnonce=abc==")]
    [InlineData("nextnonce=\"c\"; qop=auth")]
    [InlineData("nextnonce=c, nextnonce=c")]
    [InlineData("Digest nextnonce=\"c\"")]
    [InlineData("nextnonce=\"never closed")]
    public async Task A_damaged_line_without_a_proof_is_only_noted(string line)
    {
        var (reply, _) = await AskAsync(Info(line), Login(_sha256));

        Assert.Equal((ProxyResult.Connected, true), (reply.Result, reply.HasDamagedInfo));
        // A proof in the next line still counts.
        await Assert.ThrowsAsync<ProxyProofException>(() =>
            AskAsync(
                $"HTTP/1.1 200 OK\r\nProxy-Authentication-Info: {line}\r\n"
                    + "Proxy-Authentication-Info: rspauth=\"00\"\r\n\r\n",
                Login(_sha256)
            )
        );
        (reply, _) = await AskAsync(Info("nextnonce=c, qop=auth"), Login(_sha256));
        Assert.False(reply.HasDamagedInfo);
    }

    /// <summary>A proxy that refuses the login has nothing to prove.</summary>
    [Fact]
    public async Task A_proof_beside_a_refusal_is_not_read()
    {
        var answer = Wants(_sha256)
            .Replace(
                "\r\n\r\n",
                "\r\nProxy-Authentication-Info: rspauth=\"00\"\r\n\r\n",
                StringComparison.Ordinal
            );

        var (reply, _) = await AskAsync(answer, Login(_sha256));

        Assert.Equal(ProxyResult.WantsPassword, reply.Result);
    }

    private static string Info(string value) =>
        $"HTTP/1.1 200 OK\r\nProxy-Authentication-Info: {value}\r\n\r\n";

    private static string Wants(params string[] logins) =>
        "HTTP/1.1 407 Login\r\n"
        + string.Concat(logins.Select(each => $"Proxy-Authenticate: {each}\r\n"))
        + "\r\n";

    private static DigestChallenge? Best(string offered) =>
        DigestChallenge.BestOf(HttpChallenges.Read(offered));

    private static DigestLogin Login(string offered, string clientNonce = _clientNonce) =>
        new(Best(offered) ?? throw new InvalidOperationException(offered))
        {
            ClientNonce = clientNonce,
        };

    private static string Header(
        DigestLogin login,
        string user,
        string text,
        string method,
        string uri
    )
    {
        using var password = new SecretText(text);
        using var answer = login.Answer(user, password, method, uri);
        return Encoding.Latin1.GetString(answer.Header.Span);
    }

    /// <summary>One request, with a password when there is a login for it.</summary>
    private static async Task<(ProxyReply Reply, string Sent)> AskAsync(
        string answer,
        DigestLogin? login = null
    )
    {
        using var talk = new Talk(Encoding.Latin1.GetBytes(answer));
        using var password = login is null ? null : new SecretText(_password);
        var reply = await HttpProxy
            .ConnectAsync(
                talk.Stream,
                ProxyDestination.Of("mock.example", 2_022),
                "me",
                password,
                login
            )
            .Bounded();
        return (reply, await talk.SentTextAsync());
    }
}
