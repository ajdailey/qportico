using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Logins with a user certificate, and logins that name the host's key.</summary>
public sealed class CertificateLoginTests : IDisposable
{
    private const string _ecdsa = "ecdsa-sha2-nistp256";
    private const string _certified = "ecdsa-sha2-nistp256-cert-v01@openssh.com";

    private readonly TemporaryFolder _folder = new();
    private readonly TestKey _authority = TestKey.Ecdsa();

    private string KeyPath => _folder.File("key");

    private string CertificatePath => _folder.File("key-cert.pub");

    public void Dispose()
    {
        _authority.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task The_certificate_beside_a_file_logs_in()
    {
        var mock = WriteKey();
        await using var scene = FileScene();
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(_certified, query.Algorithm);
        Assert.Equal(mock.Key, Certificate.Parse(query.Key).KeyBlob.ToArray());
        await scene.AcceptKeyAsync(query);
        var signed = await scene.ReadSignedAsync();
        Assert.Equal(_certified, signed.Algorithm);
        Assert.Equal(query.Key, signed.Key);
        await scene.SucceedAsync();

        Assert.Contains(scene.Log.Lines, line =>
            line.StartsWith("Offers the certificate of", StringComparison.Ordinal)
            && line.EndsWith("name \"mock id\"", StringComparison.Ordinal)
        );
        Assert.Empty(scene.Log.Warnings);
    }

    /// <summary>The passphrase is asked for once, also when the host refuses the signature itself.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_plain_key_follows_a_refused_certificate(bool afterSignature)
    {
        var mock = WriteKey("pkcs8 aes", withPublicKey: true);
        await using var scene = FileScene(PemFiles.Passphrase);
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(_certified, query.Algorithm);
        if (afterSignature)
        {
            await scene.AcceptKeyAsync(query);
            await scene.ReadSignedAsync();
        }
        await scene.RefuseAsync(LoginScene.PublicKey);

        var plain = await scene.ReadQueryAsync();
        Assert.Equal(_ecdsa, plain.Algorithm);
        Assert.Equal(mock.Key, plain.Key);
        await scene.AcceptKeyAsync(plain);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        Assert.Equal(["passphrase 1 key"], Passphrases(scene));
    }

    [Theory]
    [InlineData("another key", "another key")]
    [InlineData("for hosts", "is not for users")]
    [InlineData("expired", "is not valid now")]
    [InlineData("not yet valid", "is not valid now")]
    [InlineData("damaged", "text is damaged")]
    [InlineData("another type named", "another type")]
    [InlineData("two lines", "not one line")]
    [InlineData("too large", "too long")]
    [InlineData("plain key", "not supported")]
    public async Task A_certificate_that_cannot_help_is_skipped_with_its_reason(
        string what,
        string reason
    )
    {
        using var other = TestKey.Ecdsa();
        var mock = WriteKey();
        var text = what switch
        {
            "another key" => (mock with { Key = other.Blob }).Line(),
            "for hosts" => (mock with { Role = 2 }).Line(),
            "expired" => (mock with { Before = 1_000 }).Line(),
            "not yet valid" => (mock with { After = ulong.MaxValue - 1 }).Line(),
            "damaged" => _certified + " A===\n",
            "another type named" => "ssh-ed25519" + mock.Line()[_certified.Length..],
            "two lines" => mock.Line() + mock.Line(),
            "too large" => mock.Line() + new string(' ', 48 * 1_024),
            _ => $"{_ecdsa} {Convert.ToBase64String(mock.Key)}\n",
        };
        await File.WriteAllTextAsync(CertificatePath, text, CancellationToken.None);
        await using var scene = FileScene();
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(_ecdsa, query.Algorithm);
        await scene.RefuseAsync(LoginScene.PublicKey);
        await scene.FailAsync(SshFailure.LoginRefused);

        var line = Assert.Single(scene.Log.Lines, line =>
            line.Contains("key-cert.pub", StringComparison.Ordinal)
        );
        Assert.Contains(reason, line, StringComparison.Ordinal);
    }

    /// <summary>Its public key saves the question before the host has accepted it, as a <c>.pub</c> file does.</summary>
    [Fact]
    public async Task A_certificate_shows_the_key_of_an_encrypted_file()
    {
        WriteKey("pkcs8 aes");
        await using var scene = FileScene(PemFiles.Passphrase);
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(_certified, query.Algorithm);
        Assert.Empty(Passphrases(scene));
        await scene.AcceptKeyAsync(query);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        Assert.Equal(["passphrase 1 key"], Passphrases(scene));
    }

    /// <summary>
    /// Nothing is signed for the certificate of another key. The key of the file is then offered alone.
    /// </summary>
    [Fact]
    public async Task A_certificate_for_another_key_than_the_unlocked_one_is_not_used()
    {
        using var other = TestKey.Ecdsa();
        var mock = WriteKey("pkcs8 aes");
        await File.WriteAllTextAsync(
            CertificatePath,
            (mock with { Key = other.Blob }).Line(),
            CancellationToken.None
        );
        await using var scene = FileScene(PemFiles.Passphrase);
        await scene.StartAsync(LoginScene.PublicKey);
        var query = await scene.ReadQueryAsync();
        Assert.Equal(_certified, query.Algorithm);
        await scene.AcceptKeyAsync(query);

        var plain = await scene.ReadQueryAsync();

        Assert.Equal(_ecdsa, plain.Algorithm);
        Assert.Equal(mock.Key, plain.Key);
        await scene.AcceptKeyAsync(plain);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();
        Assert.Contains(scene.Log.Warnings, line =>
            line.Contains("is not the one in", StringComparison.Ordinal)
            && line.Contains("key-cert.pub", StringComparison.Ordinal)
        );
    }

    /// <summary>An old <c>.pub</c> file hides the certificate only until the file is unlocked.</summary>
    [Fact]
    public async Task The_certificate_counts_again_once_the_true_key_is_known()
    {
        using var stale = TestKey.Ecdsa();
        WriteKey("pkcs8 aes");
        await File.WriteAllTextAsync(
            _folder.File("key.pub"),
            PublicKey.Parse(stale.Blob).Line,
            CancellationToken.None
        );
        await using var scene = FileScene(PemFiles.Passphrase);
        await scene.StartAsync(LoginScene.PublicKey);
        var query = await scene.ReadQueryAsync();
        Assert.Equal(_ecdsa, query.Algorithm);
        Assert.Equal(stale.Blob, query.Key);
        await scene.AcceptKeyAsync(query);

        query = await scene.ReadQueryAsync();

        Assert.Equal(_certified, query.Algorithm);
        await scene.AcceptKeyAsync(query);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();
    }

    /// <summary>The user gives no passphrase: neither form of the key is offered again.</summary>
    [Fact]
    public async Task A_skipped_passphrase_ends_the_file()
    {
        WriteKey("pkcs8 aes");
        await using var scene = FileScene();
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());

        await scene.FailAsync(SshFailure.LoginRefused);

        Assert.Equal(["passphrase 1 key"], Passphrases(scene));
    }

    /// <summary>The host lists plain names, and the signature has one.</summary>
    [Theory]
    [InlineData("rsa-sha2-256,rsa-sha2-512", "rsa-sha2-512")]
    [InlineData("rsa-sha2-256", "rsa-sha2-256")]
    public async Task An_RSA_certificate_uses_what_the_host_takes(string named, string expected)
    {
        using var key = TestKey.Rsa();
        var blob = (new MockCertificate(key, _authority) with { Role = 1 }).Build();
        await using var agent = new ScriptedAgent((blob, key));
        await using var scene = AgentScene(agent, named);
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(expected + "-cert-v01@openssh.com", query.Algorithm);
        await scene.AcceptKeyAsync(query);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        var (asked, flags) = Assert.Single(agent.SignRequests);
        Assert.Equal(blob, asked);
        Assert.Equal(expected == "rsa-sha2-512" ? 4u : 2u, flags);
    }

    [Fact]
    public async Task A_host_that_names_the_plain_algorithm_for_a_certificate_gets_no_signature()
    {
        WriteKey();
        await using var scene = FileScene();
        await scene.StartAsync(LoginScene.PublicKey);
        var query = await scene.ReadQueryAsync();

        await scene.AcceptKeyAsync(_ecdsa, query.Key);

        await scene.FailAsync(SshFailure.Other);
    }

    /// <summary>Each certificate goes before the plain key of its own pair, wherever the agent lists it.</summary>
    [Fact]
    public async Task The_agents_certificates_go_before_their_keys()
    {
        using var first = TestKey.Ecdsa();
        using var second = TestKey.Ecdsa();
        var certificate = (new MockCertificate(second, _authority) { Role = 1 }).Build();
        await using var agent = new ScriptedAgent(
            (first.Blob, first),
            (second.Blob, second),
            (certificate, second)
        );
        await using var scene = AgentScene(agent);
        await scene.StartAsync(LoginScene.PublicKey);

        foreach (var expected in new[] { first.Blob, certificate, second.Blob })
        {
            Assert.Equal(expected, (await scene.ReadQueryAsync()).Key);
            await scene.RefuseAsync(LoginScene.PublicKey);
        }
        await scene.FailAsync(SshFailure.LoginRefused);
    }

    [Fact]
    public async Task The_agents_useless_certificates_are_skipped()
    {
        using var key = TestKey.Ecdsa();
        var mock = new MockCertificate(key, _authority) { Role = 1 };
        const string hardware = "sk-ssh-ed25519@openssh.com";
        var onToken = mock with
        {
            Key = Wired.Strings(System.Text.Encoding.ASCII.GetBytes(hardware), new byte[32], [1]),
            // The host judges the authority, which can be of any type.
            AuthorityKey = Wired.Strings("ssh-mock"u8.ToArray(), [1]),
        };
        await using var agent = new ScriptedAgent(
            ((mock with { Role = 2 }).Build(), key),
            ((mock with { Before = 1_000 }).Build(), key),
            (onToken.Build(), key)
        );
        await using var scene = AgentScene(agent);
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal("sk-ssh-ed25519-cert-v01@openssh.com", query.Algorithm);
        await scene.RefuseAsync(LoginScene.PublicKey);
        await scene.FailAsync(SshFailure.LoginRefused);

        Assert.Equal(
            2,
            scene.Log.Lines.Count(line =>
                line.StartsWith("Skipped a key of the agent", StringComparison.Ordinal)
            )
        );
    }

    /// <summary>An agent's key limited to hosts needs the host's key inside what it signs.</summary>
    [Theory]
    [InlineData("0", true)]
    [InlineData("1", false)]
    [InlineData(null, false)]
    public async Task The_login_names_the_hosts_key_where_the_host_takes_it(
        string? version,
        bool expected
    )
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key);
        await using var scene = AgentScene(agent, hostBound: version);
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        await scene.AcceptKeyAsync(query);
        var signed = await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        var host = expected ? scene.Host.PublicKey : null;
        Assert.Equal(host, query.HostKey);
        Assert.Equal(host, signed.HostKey);
    }

    /// <summary>
    /// From the offer to what the session shows. The agent and the host get the host's certificate as it came.
    /// </summary>
    [Fact]
    public async Task A_certified_host_is_trusted_and_named_by_its_certificate()
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key);
        var knownHosts = _folder.File("known_hosts");
        await File.WriteAllTextAsync(
            knownHosts,
            $"@cert-authority mock.example {PublicKey.Parse(_authority.Blob).Line}\n",
            CancellationToken.None
        );
        var host = new ScriptedHost();
        host.Init = host.Init with { HostKeys = [_certified, _ecdsa] };
        host.ShownKey = new MockCertificate(host.OwnKey, _authority)
        {
            Principals = ["mock.example"u8.ToArray()],
        }.Build();
        await using var scene = new LoginScene
        {
            Host = host,
            Agent = agent,
            Credentials = [new SshAgentCredential()],
            HostBound = "0",
            KnownHosts = [knownHosts],
        };
        await scene.StartAsync(LoginScene.PublicKey);
        var query = await scene.ReadQueryAsync();
        await scene.AcceptKeyAsync(query);
        await scene.ReadSignedAsync();
        var login = await scene.SucceedAsync();

        Assert.Empty(scene.Questions.Asked);
        Assert.Equal(host.ShownKey, query.HostKey);
        Assert.Equal(
            host.ShownKey,
            new Ssh.Client.Wire.WireReader(
                agent.Requests.First().AsSpan(1 + 4 + "session-bind@openssh.com".Length)
            )
                .ReadString()
                .ToArray()
        );
        var protection = login.Protection;
        Assert.Equal("mock id", protection.Certificate!.Id);
        Assert.Equal(
            PublicKey.FingerprintOf(_authority.Blob),
            protection.Certificate.AuthorityFingerprint
        );
        Assert.Equal(PublicKey.FingerprintOf(host.OwnKey), protection.HostKey.Fingerprint);
        Assert.Equal(_ecdsa, protection.HostKey.Type);
    }

    /// <summary>Two certificates near their bound do not fit into one packet with a signature.</summary>
    [Fact]
    public async Task Without_room_for_the_hosts_key_the_plain_request_goes_out()
    {
        using var key = TestKey.Ecdsa();
        var large = new MockCertificate(key, _authority)
        {
            Role = 1,
            Principals = [.. Enumerable.Repeat(new byte[1_000], 31)],
        };
        await using var agent = new ScriptedAgent((large.Build(), key));
        var host = new ScriptedHost();
        host.Init = host.Init with { HostKeys = [_certified] };
        host.ShownKey = (large with { Key = host.OwnKey, Role = 2 }).Build();
        Assert.True(host.ShownKey.Length + large.Build().Length > PublicKeyLogin.MostKeyBytes);
        var knownHosts = _folder.File("known_hosts");
        await File.WriteAllTextAsync(
            knownHosts,
            $"@cert-authority mock.example {PublicKey.Parse(_authority.Blob).Line}\n",
            CancellationToken.None
        );
        await using var scene = new LoginScene
        {
            Host = host,
            Agent = agent,
            Credentials = [new SshAgentCredential()],
            HostBound = "0",
            KnownHosts = [knownHosts],
            Questions = new Questions { TrustOther = _ => SshTrust.Once },
        };
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Null(query.HostKey);
        await scene.AcceptKeyAsync(query);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();
    }

    [Theory]
    [InlineData(SshTrust.Always, 1)]
    [InlineData(SshTrust.Once, 0)]
    public async Task A_host_that_could_not_be_remembered_is_reported_once(
        SshTrust answer,
        int expected
    )
    {
        // A folder in the place of the file's folder cannot be made below a file.
        await File.WriteAllTextAsync(_folder.File("file"), "", CancellationToken.None);
        var path = _folder.File("file", "known_hosts");
        var questions = new Questions
        {
            Trust = (_, _) => ValueTask.FromResult(answer),
            Passwords = ["right"],
        };
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            KnownHosts = [path],
            Questions = questions,
        };
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.SucceedAsync();

        Assert.Equal(Enumerable.Repeat(path, expected), questions.NotRemembered);
    }

    /// <summary>Writes a key file and a valid certificate for it, and returns the latter.</summary>
    private MockCertificate WriteKey(string format = "pkcs8", bool withPublicKey = false)
    {
        var (text, publicKey) = PemFiles.Create("nistP256", format);
        KeyFiles.Write(KeyPath, text);
        if (withPublicKey)
        {
            File.WriteAllText(_folder.File("key.pub"), PublicKey.Parse(publicKey).Line);
        }
        var mock = new MockCertificate(publicKey, _authority) { Role = 1 };
        File.WriteAllText(CertificatePath, mock.Line());
        return mock;
    }

    /// <summary>What was asked after the question about the host.</summary>
    private static IEnumerable<string> Passphrases(LoginScene scene) =>
        scene.Questions.Asked.Where(asked => !asked.StartsWith("trust", StringComparison.Ordinal));

    private LoginScene FileScene(params string[] passphrases) =>
        new()
        {
            Credentials = [new SshKeyFileCredential(KeyPath)],
            Questions = new Questions
            {
                Passphrases = passphrases,
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };

    private static LoginScene AgentScene(
        ScriptedAgent agent,
        string? algorithms = null,
        string? hostBound = null
    ) =>
        new()
        {
            Agent = agent,
            Credentials = [new SshAgentCredential()],
            SignatureAlgorithms = algorithms,
            HostBound = hostBound,
        };
}
