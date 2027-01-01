using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>A login with an agent: what it learns, which of its keys count, and what it can do wrong.</summary>
public sealed class AgentLoginTests
{
    /// <summary>An agent with a key limited to hosts verifies this before it signs.</summary>
    [Fact]
    public async Task The_agent_learns_the_hosts_key_and_signature_before_it_is_asked_for_keys()
    {
        using var key = TestKey.Rsa();
        await using var agent = new ScriptedAgent(key);
        await using var scene = Create(agent);
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        Assert.Equal("rsa-sha2-512", (await scene.ReadSignedAsync()).Algorithm);
        await scene.SucceedAsync();

        // The login alone needs the agent.
        await agent.Closed.Bounded();
        Assert.Equal(
            [ScriptedAgent.Extension, ScriptedAgent.ListKeys, ScriptedAgent.SignRequest],
            agent.Requests.Select(request => request[0])
        );
        var reader = new WireReader(agent.Requests.First().AsSpan(1));
        reader.ReadString();
        var host = PublicKey.Parse(reader.ReadString());
        var session = reader.ReadString();
        Assert.Equal(scene.Host.SessionId, session.ToArray());
        Signatures.Verify(host, "ecdsa-sha2-nistp256", session, reader.ReadString());
    }

    [Fact]
    public async Task Keys_that_cannot_be_used_are_skipped_and_hardware_keys_are_not()
    {
        const string hardware = "sk-ssh-ed25519@openssh.com";
        using var short1024 = System.Security.Cryptography.RSA.Create(1024);
        var numbers = short1024.ExportParameters(includePrivateParameters: false);
        using var key = TestKey.Ecdsa();
        var blob = Wired.Strings(
            Encoding.ASCII.GetBytes(hardware),
            new byte[32],
            "ssh:"u8.ToArray()
        );
        byte[] signature =
        [
            .. Wired.Strings(Encoding.ASCII.GetBytes(hardware), new byte[64]),
            1,
            0,
            0,
            0,
            9,
        ];
        await using var agent = new ScriptedAgent(
            (KeyBlobs.Rsa(numbers.Exponent!, numbers.Modulus!), key),
            (Wired.Strings("ssh-dss"u8.ToArray(), [1]), key),
            (Wired.Strings("ssh-ed25519-cert-v01@openssh.com"u8.ToArray(), [1]), key),
            ([0, 0], key),
            (new byte[5_000], key),
            (blob, key)
        );
        agent.Answer = request =>
            Task.FromResult(
                request[0] == ScriptedAgent.SignRequest
                    ? ScriptedAgent.Message(ScriptedAgent.SignResponse, Wired.Strings(signature))
                    : null
            );
        await using var scene = Create(agent);
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(blob, query.Key);
        await scene.AcceptKeyAsync(query);
        // We cannot verify it; it goes to the host as it is.
        Assert.Equal(signature, (await scene.ReadAsync()).Signature);
        await scene.SucceedAsync();
    }

    [Theory]
    [InlineData("other key", true)]
    [InlineData("other algorithm", true)]
    [InlineData("dies", false)]
    [InlineData("too long", false)]
    public async Task A_signature_the_agent_gets_wrong_is_not_sent(string kind, bool goesOn)
    {
        using var first = TestKey.Ecdsa();
        using var second = TestKey.Ecdsa();
        var signed = 0;
        await using var agent = new ScriptedAgent(first, second);
        agent.Answer = request =>
            Task.FromResult(
                request[0] != ScriptedAgent.SignRequest || signed++ > 0
                    ? null
                    : kind switch
                    {
                        "other key" => Response(second.Sign("ecdsa-sha2-nistp256", [1])),
                        "other algorithm" => Response(first.Sign("ecdsa-sha2-nistp384", [1])),
                        "dies" => [],
                        _ => ScriptedAgent.Length((256 * 1024) + 1),
                    }
            );
        await using var scene = Create(agent, new SshPasswordCredential());
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());

        // An agent that still answers keeps its other keys.
        if (goesOn)
        {
            var query = await scene.ReadQueryAsync();
            Assert.Equal(second.Blob, query.Key);
            await scene.RefuseAsync(LoginScene.Password);
        }
        Assert.Equal("right", (await scene.ReadAsync()).Password);
        await scene.SucceedAsync();

        Assert.Single(scene.Log.Warnings);
    }

    /// <summary>The next agent is opened only then, and one that fails does not keep it from its turn.</summary>
    [Theory]
    [InlineData("refused")]
    [InlineData("dies")]
    [InlineData("missing")]
    public async Task The_keys_of_the_next_agent_follow(string kind)
    {
        using var key = TestKey.Ecdsa();
        using var other = TestKey.Ecdsa();
        await using var first = new ScriptedAgent(key);
        await using var second = new ScriptedAgent(other);
        if (kind == "dies")
        {
            first.Answer = _ => Task.FromResult<byte[]?>([]);
        }
        await using var scene = new LoginScene
        {
            Agents = [kind == "missing" ? new NoPipe() : first, second],
            Credentials = [new SshAgentCredential()],
        };
        await scene.StartAsync(LoginScene.PublicKey);
        if (kind == "refused")
        {
            Assert.Equal(key.Blob, (await scene.ReadQueryAsync()).Key);
            Assert.Empty(second.Requests);
            await scene.RefuseAsync(LoginScene.PublicKey);
        }

        var query = await scene.ReadQueryAsync();
        // One login has one connection to an agent at a time.
        await first.Closed.Bounded();
        Assert.Equal(other.Blob, query.Key);
        await scene.AcceptKeyAsync(query);
        Assert.Equal(other.Blob, (await scene.ReadSignedAsync()).Key);
        await scene.SucceedAsync();

        Assert.Equal(kind == "refused" ? 0 : 1, scene.Log.Warnings.Count);
    }

    private sealed class NoPipe : IAgentEndpoint
    {
        public string Name => "missing";

        public Task<Stream> OpenAsync(CancellationToken cancel) =>
            throw new IOException("Nothing listens.");
    }

    private static byte[] Response(byte[] signature) =>
        ScriptedAgent.Message(ScriptedAgent.SignResponse, Wired.Strings(signature));

    private static LoginScene Create(ScriptedAgent agent, params SshCredential[] more) =>
        new()
        {
            Agent = agent,
            Credentials = [new SshAgentCredential(), .. more],
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
}
