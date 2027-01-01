using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Forwarding;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Login;

namespace QPortico.Ssh.Tests.Client.Forwarding;

/// <summary>What a host gets from the user's agent, and what it does not.</summary>
public sealed class ForwardedAgentTests : IDisposable
{
    private const string _ecdsa = "ecdsa-sha2-nistp256";

    private readonly TestKey _key = TestKey.Ecdsa();
    private readonly TestKey _rsa = TestKey.Rsa();
    private readonly TemporaryFolder _folder = new();

    public void Dispose()
    {
        _key.Dispose();
        _rsa.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task The_host_gets_a_list_and_a_signature_after_a_yes()
    {
        await using var agent = new ScriptedAgent(_key, _rsa);
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);

        var keys = AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List));
        Assert.Empty(scene.Questions.AgentUses);
        var data = AgentMessages.Login(_key.Blob);
        var signature = AgentMessages.Signature(
            await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, data))
        );

        Assert.Equal([_key.Blob, _rsa.Blob], keys.Select(key => key.Blob));
        Assert.All(keys, key => Assert.Equal("comment", key.Comment));
        Signatures.Verify(PublicKey.Parse(_key.Blob), _ecdsa, data, signature);
        var use = Assert.Single(scene.Questions.AgentUses);
        Assert.Empty(use.Behind);
        Assert.Equal(
            (
                new SshKeyName(_ecdsa, PublicKey.FingerprintOf(_key.Blob)),
                "comment",
                new SshLoginSigning("root", null)
            ),
            (use.Key, use.Comment, use.Purpose)
        );
        // Nothing of the agent stays open for the host.
        await agent.Closed.Bounded();
    }

    /// <summary>The agent can then keep the keys back that the user has limited to other hosts.</summary>
    [Fact]
    public async Task The_agent_learns_first_that_a_program_on_this_host_asks()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);

        await scene.AskAsync(await scene.OpenAsync(1), AgentMessages.List);

        Assert.Equal(
            [ScriptedAgent.Extension, ScriptedAgent.ListKeys],
            agent.Requests.Select(request => request[0])
        );
        var reader = new WireReader(agent.Requests.First().AsSpan(1));
        Assert.Equal("session-bind@openssh.com", reader.ReadName());
        var host = PublicKey.Parse(reader.ReadString());
        var session = reader.ReadString();
        Assert.Equal(scene.Channels.Host.SessionId, session.ToArray());
        Signatures.Verify(host, _ecdsa, session, reader.ReadString());
        Assert.True(reader.ReadBoolean());
        reader.End();
    }

    /// <summary>A comment can come from a file of someone else. The terminal of the host would obey it.</summary>
    [Fact]
    public async Task A_comment_reaches_the_host_cleaned_and_cut()
    {
        await using var agent = new ScriptedAgent(_key)
        {
            Comment = Encoding.UTF8.GetBytes("\u001b[2J\r\n\u202e" + new string('\u00e9', 5000)),
        };
        await using var scene = await ForwardingScene.StartAsync(agent);

        var keys = AgentMessages.Keys(
            await scene.AskAsync(await scene.OpenAsync(1), AgentMessages.List)
        );

        var comment = Assert.Single(keys).Comment;
        Assert.Equal(AgentClient.LongestComment, comment.Length);
        Assert.EndsWith("\u00e9", comment, StringComparison.Ordinal);
        Assert.DoesNotContain(comment, each => char.IsControl(each) || each == '\u202e');
    }

    [Theory]
    [InlineData(2, "rsa-sha2-256")]
    [InlineData(4, "rsa-sha2-512")]
    [InlineData(0, null)]
    public async Task An_RSA_key_never_signs_over_SHA_1(uint flags, string? algorithm)
    {
        await using var agent = new ScriptedAgent(_rsa);
        await using var scene = await ForwardingScene.StartAsync(agent);

        var answer = await scene.AskAsync(
            await scene.OpenAsync(1),
            AgentMessages.Sign(_rsa.Blob, [1], flags)
        );

        if (algorithm is null)
        {
            Assert.Equal(AgentMessages.Refusal, answer);
            Assert.Empty(scene.Questions.AgentUses);
            return;
        }
        Signatures.Verify(
            PublicKey.Parse(_rsa.Blob),
            algorithm,
            [1],
            AgentMessages.Signature(answer)
        );
    }

    [Fact]
    public async Task A_no_is_a_refusal_and_the_agent_is_not_asked_to_sign()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);
        scene.Questions.Allow = (_, _) => Task.FromResult(false);
        var number = await scene.OpenAsync(1);

        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]))
        );

        Assert.Empty(agent.SignRequests);
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));
    }

    /// <summary>Adding, removing and locking keys, smart cards, extensions and what is not a request.</summary>
    [Fact]
    public async Task Nothing_else_reaches_the_agent()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);
        byte[][] others =
        [
            [1],
            [9],
            [17, .. Wired.Strings(_key.Blob, "x"u8.ToArray())],
            [18, .. Wired.Strings(_key.Blob)],
            [19],
            [20, .. Wired.Strings("card"u8.ToArray(), "1234"u8.ToArray())],
            [21, .. Wired.Strings("card"u8.ToArray(), "1234"u8.ToArray())],
            [22, .. Wired.Strings("lock"u8.ToArray())],
            [23, .. Wired.Strings("lock"u8.ToArray())],
            [25],
            [26],
            [27, .. Wired.Strings("query"u8.ToArray())],
            [27, .. Wired.Strings("session-bind@openssh.com"u8.ToArray(), [1], [2], [3]), 0],
            [13],
            [255],
        ];
        foreach (var message in others)
        {
            Assert.Equal(AgentMessages.Refusal, await scene.AskAsync(number, message));
        }

        Assert.Equal(0, agent.Connections);
        Assert.Empty(scene.Questions.AgentUses);
    }

    [Fact]
    public async Task A_key_that_is_not_on_the_list_gets_no_question()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);

        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(
                await scene.OpenAsync(1),
                AgentMessages.Sign(_rsa.Blob, [1], AgentRequest.Sha256)
            )
        );

        Assert.Empty(scene.Questions.AgentUses);
        Assert.Empty(agent.SignRequests);
    }

    /// <summary>A saved host that names a key shows only that one, and its certificate.</summary>
    [Fact]
    public async Task Only_the_named_key_and_its_certificate_show()
    {
        var file = _folder.File("key");
        var certificate = new MockCertificate(_key, _rsa)
        {
            Role = (uint)CertificateRole.User,
            Algorithm = "rsa-sha2-256",
        }.Build();
        await File.WriteAllTextAsync(
            $"{file}.pub",
            $"{_ecdsa} {Convert.ToBase64String(_key.Blob)} comment\n",
            CancellationToken.None
        );
        await using var agent = new ScriptedAgent(
            (_rsa.Blob, _rsa),
            (_key.Blob, _key),
            (certificate, _key)
        );
        await using var scene = await ForwardingScene.CreateAsync(
            [agent],
            new SshAgentForwarding { KeyFile = file }
        );
        await scene.RunAsync();
        var number = await scene.OpenAsync(1);

        var keys = AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List));
        var refused = await scene.AskAsync(
            number,
            AgentMessages.Sign(_rsa.Blob, [1], AgentRequest.Sha256)
        );
        var signature = AgentMessages.Signature(
            await scene.AskAsync(number, AgentMessages.Sign(certificate, [1]))
        );

        Assert.Equal([_key.Blob, certificate], keys.Select(key => key.Blob));
        Assert.Equal(AgentMessages.Refusal, refused);
        Signatures.Verify(PublicKey.Parse(_key.Blob), _ecdsa, [1], signature);
        var shown = Assert.Single(scene.Questions.AgentUses).Certificate!;
        Assert.Equal("mock id", shown.Id);
        Assert.Equal(["river"], shown.Users);
        Assert.Equal(
            new SshKeyName(_ecdsa, PublicKey.FingerprintOf(_key.Blob)),
            Assert.Single(scene.Questions.AgentUses).Key
        );
    }

    [Theory]
    [InlineData(null)]
    [InlineData("mock")]
    [InlineData("ssh-ed25519 AAAA")]
    public async Task Without_the_public_key_of_the_named_file_the_host_gets_none(string? content)
    {
        var file = _folder.File("key");
        if (content is not null)
        {
            await File.WriteAllTextAsync($"{file}.pub", content, CancellationToken.None);
        }
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.CreateAsync(
            [agent],
            new SshAgentForwarding { KeyFile = file }
        );
        await scene.RunAsync();

        Assert.Empty(
            AgentMessages.Keys(await scene.AskAsync(await scene.OpenAsync(1), AgentMessages.List))
        );

        Assert.Equal(0, agent.Connections);
        Assert.Single(scene.Channels.Log.Warnings);
    }

    /// <summary>A host could otherwise keep the agent busy while nobody is asked.</summary>
    [Fact]
    public async Task In_a_pause_no_agent_is_opened_for_a_signature()
    {
        await using var agent = new ScriptedAgent(_key);
        await using var scene = await ForwardingScene.StartAsync(agent);
        scene.Questions.Allow = (_, _) => Task.FromResult(false);
        var number = await scene.OpenAsync(1);
        for (var i = 0; i < AgentPermission.MostRefusals; i++)
        {
            await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]));
        }
        var before = agent.Connections;

        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]))
        );

        Assert.Equal(before, agent.Connections);
        // A list needs no question, so it goes on.
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));
        Assert.Equal(before + 1, agent.Connections);
    }

    /// <summary>A key of both shows once, and the agent that listed it signs.</summary>
    [Fact]
    public async Task Several_agents_are_one_list_and_a_dead_one_costs_only_its_keys()
    {
        await using var dead = new ScriptedAgent(_key)
        {
            Answer = _ => Task.FromResult<byte[]?>([]),
        };
        await using var first = new ScriptedAgent(_key);
        await using var second = new ScriptedAgent(_key, _rsa);
        await using var scene = await ForwardingScene.StartAsync(
            new MissingAgent(),
            dead,
            first,
            second
        );
        var number = await scene.OpenAsync(1);

        var keys = AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List));
        await scene.AskAsync(number, AgentMessages.Sign(_rsa.Blob, [1], AgentRequest.Sha256));

        Assert.Equal([_key.Blob, _rsa.Blob], keys.Select(key => key.Blob));
        Assert.Empty(first.SignRequests);
        Assert.Single(second.SignRequests);
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("other type")]
    [InlineData("rest")]
    [InlineData("end")]
    [InlineData("other key")]
    [InlineData("other algorithm")]
    public async Task A_bad_signature_of_the_agent_is_a_refusal(string kind)
    {
        using var other = TestKey.Ecdsa();
        var good = _key.Sign(_ecdsa, [1]);
        await using var agent = new ScriptedAgent(_key)
        {
            Answer = request =>
                Task.FromResult<byte[]?>(
                    request[0] != ScriptedAgent.SignRequest
                        ? null
                        : kind switch
                        {
                            "refusal" => ScriptedAgent.Message(ScriptedAgent.Failure),
                            "other type" => ScriptedAgent.Message(ScriptedAgent.Success),
                            "rest" => ScriptedAgent.Message(
                                ScriptedAgent.SignResponse,
                                Wired.Strings(good),
                                [0]
                            ),
                            "end" => [],
                            "other key" => Signed(other.Sign(_ecdsa, [1])),
                            _ => Signed(_rsa.Sign("rsa-sha2-256", [1])),
                        }
                ),
        };
        await using var scene = await ForwardingScene.StartAsync(agent);
        var number = await scene.OpenAsync(1);

        Assert.Equal(
            AgentMessages.Refusal,
            await scene.AskAsync(number, AgentMessages.Sign(_key.Blob, [1]))
        );
        Assert.Single(AgentMessages.Keys(await scene.AskAsync(number, AgentMessages.List)));

        static byte[] Signed(byte[] signature) =>
            ScriptedAgent.Message(ScriptedAgent.SignResponse, Wired.Strings(signature));
    }
}
