using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Logins with the certificates and the agent's keys that the user names by their files.</summary>
public sealed class NamedKeyLoginTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly TestKey _authority = TestKey.Ecdsa();
    private readonly TestKey _first = TestKey.Ecdsa();
    private readonly TestKey _second = TestKey.Ecdsa();

    private string KeyPath => _folder.File("key");

    public void Dispose()
    {
        _first.Dispose();
        _second.Dispose();
        _authority.Dispose();
        _folder.Dispose();
    }

    [Theory]
    [InlineData("public key")]
    [InlineData("public key beside")]
    [InlineData("certificate")]
    public async Task Only_the_named_keys_of_an_agent_are_offered(string how)
    {
        var path = _folder.File("second");
        var line = PublicKey.Parse(_second.Blob).Line + " comment\n";
        File.WriteAllText(how == "public key beside" ? path + ".pub" : path, line);
        var certificate = Certify(_second).Build();
        await using var agent = new ScriptedAgent(_first, _second);
        await using var scene = AgentScene(
            agent,
            new SshAgentCredential { Only = how == "certificate" ? [] : [path] },
            how == "certificate" ? [Save("named", certificate)] : []
        );
        await scene.StartAsync(LoginScene.PublicKey);

        byte[][] expected = how == "certificate" ? [certificate, _second.Blob] : [_second.Blob];
        await RefuseEachAsync(scene, expected);
    }

    /// <summary>Nobody is asked for the passphrase of a key that the agent has.</summary>
    [Theory]
    [InlineData("pkcs8", true)]
    [InlineData("pkcs8 aes", false)]
    public async Task A_private_key_file_names_its_key_when_it_shows_it(string format, bool offered)
    {
        var (text, publicKey) = PemFiles.Create("nistP256", format);
        KeyFiles.Write(KeyPath, text);
        await using var agent = new ScriptedAgent((_first.Blob, _first), (publicKey, _second));
        await using var scene = AgentScene(agent, new SshAgentCredential { Only = [KeyPath] });
        await scene.StartAsync(LoginScene.PublicKey);

        await RefuseEachAsync(scene, offered ? [publicKey] : []);

        Assert.DoesNotContain(scene.Questions.Asked, asked =>
            asked.StartsWith("passphrase", StringComparison.Ordinal)
        );
    }

    /// <summary>What cannot be read never opens the way for the other keys.</summary>
    [Theory]
    [InlineData("nothing")]
    [InlineData("missing")]
    [InlineData("damaged")]
    [InlineData("folder")]
    [InlineData("too long")]
    public async Task Without_a_usable_file_no_key_is_offered(string what)
    {
        switch (what)
        {
            case "damaged":
                File.WriteAllText(KeyPath, "ssh-ed25519 A===");
                break;
            case "too long":
                File.WriteAllText(
                    KeyPath,
                    PublicKey.Parse(_first.Blob).Line + new string(' ', 64 * 1_024)
                );
                break;
            case "folder":
                Directory.CreateDirectory(KeyPath);
                break;
        }
        await using var agent = new ScriptedAgent(_first);
        await using var scene = AgentScene(
            agent,
            new SshAgentCredential { Only = what == "nothing" ? [] : [KeyPath] }
        );
        await scene.StartAsync(LoginScene.PublicKey);

        await scene.FailAsync(SshFailure.LoginRefused);

        Assert.Empty(agent.SignRequests);
        if (what != "nothing")
        {
            Assert.Contains(scene.Log.Lines, line =>
                line.StartsWith("No key of an agent is known", StringComparison.Ordinal)
            );
        }
    }

    /// <summary>The agent has only the plain key, so that signs; the host gets the certificate.</summary>
    [Fact]
    public async Task A_named_certificate_goes_before_the_key_of_the_agent()
    {
        var certificate = Certify(_second).Build();
        await using var agent = new ScriptedAgent(_first, _second);
        await using var scene = AgentScene(
            agent,
            new SshAgentCredential(),
            [Save("named", certificate)]
        );
        await scene.StartAsync(LoginScene.PublicKey);
        Assert.Equal(_first.Blob, (await scene.ReadQueryAsync()).Key);
        await scene.RefuseAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(certificate, query.Key);
        await scene.AcceptKeyAsync(query);
        var signed = await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        Assert.Equal(query.Key, signed.Key);
        Assert.Equal(_second.Blob, Assert.Single(agent.SignRequests).Key);
    }

    [Fact]
    public async Task A_certificate_the_agent_has_too_is_offered_once()
    {
        var certificate = Certify(_first).Build();
        await using var agent = new ScriptedAgent((_first.Blob, _first), (certificate, _first));
        await using var scene = AgentScene(
            agent,
            new SshAgentCredential(),
            [Save("named", certificate)]
        );
        await scene.StartAsync(LoginScene.PublicKey);

        await RefuseEachAsync(scene, certificate, _first.Blob);
    }

    /// <summary>One that lies beside the file goes first, and one that is named too is offered once.</summary>
    [Fact]
    public async Task Named_certificates_go_before_the_key_of_a_file()
    {
        var (text, publicKey) = PemFiles.Create("nistP256", "pkcs8");
        KeyFiles.Write(KeyPath, text);
        var mock = new MockCertificate(publicKey, _authority) { Role = 1 };
        var beside = mock.Build();
        Save("key-cert.pub", beside);
        await using var scene = new LoginScene
        {
            Credentials = [new SshKeyFileCredential(KeyPath)],
            Change = target =>
                target with
                {
                    Certificates =
                    [
                        Save("other", Certify(_first).Build()),
                        Save("named", (mock with { Serial = 8 }).Build()),
                        Save("again", beside),
                    ],
                },
        };
        await scene.StartAsync(LoginScene.PublicKey);

        Assert.Equal(7ul, Certificate.Parse((await scene.ReadQueryAsync()).Key).Serial);
        await scene.RefuseAsync(LoginScene.PublicKey);
        var second = await scene.ReadQueryAsync();
        Assert.Equal(8ul, Certificate.Parse(second.Key).Serial);
        await scene.AcceptKeyAsync(second);
        await scene.ReadSignedAsync();
        await scene.RefuseAsync(LoginScene.PublicKey);
        var plain = await scene.ReadQueryAsync();
        Assert.Equal(publicKey, plain.Key);
        await scene.AcceptKeyAsync(plain);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("expired")]
    [InlineData("for hosts")]
    public async Task A_named_certificate_that_cannot_help_is_skipped_with_a_warning(string what)
    {
        var mock = Certify(_first);
        var path = what switch
        {
            "missing" => _folder.File("missing"),
            "expired" => Save("named", (mock with { Before = 1_000 }).Build()),
            _ => Save("named", (mock with { Role = 2 }).Build()),
        };
        await using var agent = new ScriptedAgent(_first, _second);
        await using var scene = AgentScene(agent, new SshAgentCredential(), [path]);
        await scene.StartAsync(LoginScene.PublicKey);

        await RefuseEachAsync(scene, _first.Blob, _second.Blob);

        Assert.StartsWith(
            "Not used: ",
            Assert.Single(scene.Log.Warnings),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/mock/agent")]
    public async Task The_agent_is_looked_for_where_the_credential_says(string? address)
    {
        await using var agent = new ScriptedAgent(_first);
        await using var scene = AgentScene(agent, new SshAgentCredential { Address = address });
        await scene.StartAsync(LoginScene.PublicKey);

        await RefuseEachAsync(scene, _first.Blob);

        Assert.Equal(address, scene.AgentAddress);
    }

    /// <summary>Each has its own connection, which is closed, and a refused key is not offered again.</summary>
    [Fact]
    public async Task Two_agent_credentials_do_not_mix()
    {
        await using var agent = new ScriptedAgent(_first, _second);
        var path = _folder.File("second.pub");
        File.WriteAllText(path, PublicKey.Parse(_second.Blob).Line);
        await using var scene = new LoginScene
        {
            Agent = agent,
            Credentials = [new SshAgentCredential { Only = [path] }, new SshAgentCredential()],
        };
        await scene.StartAsync(LoginScene.PublicKey);

        await RefuseEachAsync(scene, _second.Blob, _first.Blob);

        Assert.Equal(2, agent.Connections);
        await agent.Closed.Bounded();
    }

    private static async Task RefuseEachAsync(LoginScene scene, params byte[][] expected)
    {
        foreach (var key in expected)
        {
            Assert.Equal(key, (await scene.ReadQueryAsync()).Key);
            await scene.RefuseAsync(LoginScene.PublicKey);
        }
        await scene.FailAsync(SshFailure.LoginRefused);
    }

    private MockCertificate Certify(TestKey key) => new(key, _authority) { Role = 1 };

    private string Save(string name, byte[] certificate)
    {
        var path = _folder.File(name);
        File.WriteAllText(
            path,
            $"ecdsa-sha2-nistp256-cert-v01@openssh.com {Convert.ToBase64String(certificate)}\n"
        );
        return path;
    }

    private static LoginScene AgentScene(
        ScriptedAgent agent,
        SshAgentCredential credential,
        string[]? certificates = null
    ) =>
        new()
        {
            Agent = agent,
            Credentials = [credential],
            Change = target => target with { Certificates = certificates ?? [] },
        };
}
