using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Which credential is used when, and what a login shows of itself before that.</summary>
public sealed class LoginOrderTests
{
    [Fact]
    public async Task A_host_that_asks_for_nothing_lets_the_user_in_without_a_question()
    {
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions { Passwords = ["right"], Trust = Once },
        };
        await scene.StartAsync();

        var login = await scene.SucceedAsync();

        Assert.Equal("curve25519-sha256", login.Protection.KeyExchange);
        Assert.Equal("aes256-ctr", login.Protection.Cipher);
        Assert.Equal("ecdsa-sha2-nistp256", login.Protection.HostKey.Type);
        Assert.Equal(
            ("mock.example", 22),
            (login.Protection.HostKey.Host, login.Protection.HostKey.Port)
        );
        Assert.DoesNotContain(scene.Questions.Asked, each =>
            each.StartsWith("password", StringComparison.Ordinal)
        );
        // The bounds from before the login are gone, and channels are allowed.
        await scene.Host.SendAsync(OpenLink.Data(7));
        Assert.Equal(7, OpenLink.Number(await login.Link.ReadAsync(CancellationToken.None)));
    }

    /// <summary>The user's name, keys and answers are for a host the user trusts.</summary>
    [Fact]
    public async Task Nothing_of_the_login_is_sent_to_a_host_that_is_not_trusted()
    {
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions { Trust = (_, _) => ValueTask.FromResult(SshTrust.No) },
        };
        scene.Begin();
        await scene.Host.StartAsync();
        await scene.Host.ReplyAsync();

        var e = await scene.FailAsync(SshFailure.HostNotTrusted);

        Assert.NotNull(e.HostKey);
        Assert.Single(scene.Questions.Asked);
    }

    /// <summary>The key is trusted, but the host has not shown that it has the session's keys.</summary>
    [Fact]
    public async Task Nothing_of_the_login_is_sent_before_the_hosts_new_keys()
    {
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions { Passwords = ["right"], Trust = Once },
        };
        scene.Begin();
        await scene.Host.StartAsync();
        await scene.Host.ReplyAsync();
        await scene.Host.ReadNewKeysAsync();
        await scene.Host.SendAsync([MessageType.LoginSuccess]);

        await scene.FailAsync(SshFailure.Other);

        Assert.Single(scene.Questions.Asked);
    }

    [Fact]
    public async Task A_credential_the_host_does_not_take_is_skipped()
    {
        using var key = TestKey.Ecdsa();
        await using var scene = new LoginScene
        {
            Credentials =
            [
                new SshPasswordCredential(),
                new SshInteractiveCredential(),
                new SshSignerCredential(key),
            ],
            Questions = new Questions { Passwords = ["right"], Trust = Once },
        };
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        await scene.AcceptKeyAsync(query);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        Assert.Single(scene.Questions.Asked);
    }

    [Fact]
    public async Task After_a_part_of_the_login_the_order_starts_again_without_what_was_used()
    {
        using var refused = TestKey.Ecdsa();
        using var taken = TestKey.Ecdsa();
        await using var scene = new LoginScene
        {
            Credentials =
            [
                new SshPasswordCredential(),
                new SshSignerCredential(refused),
                new SshSignerCredential(taken),
            ],
            Questions = new Questions { Passwords = ["right"], Trust = Once },
        };
        await scene.StartAsync(LoginScene.PublicKey);
        Assert.Equal(refused.Blob, (await scene.ReadQueryAsync()).Key);
        await scene.RefuseAsync(LoginScene.PublicKey);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await scene.ReadSignedAsync();

        // The password was skipped before, and its turn comes first now. Nothing is used twice.
        await scene.AcceptPartAsync(LoginScene.PublicKey, LoginScene.Password);
        Assert.Equal("right", (await scene.ReadAsync()).Password);
        await scene.AcceptPartAsync(LoginScene.PublicKey, LoginScene.Password);

        await scene.FailAsync(SshFailure.LoginRefused);
        Assert.Equal(
            ["password 1"],
            scene.Questions.Asked.Where(each =>
                each.StartsWith("password", StringComparison.Ordinal)
            )
        );
    }

    [Fact]
    public async Task An_empty_list_of_methods_ends_the_login()
    {
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential(), new SshInteractiveCredential()],
            Questions = new Questions { Passwords = ["right"], Trust = Once },
        };
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.AcceptPartAsync();

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    [Fact]
    public async Task The_refusal_names_what_the_host_would_take()
    {
        await using var scene = new LoginScene { Credentials = [new SshPasswordCredential()] };
        await scene.StartAsync("gssapi-with-mic", "hostbased");

        var e = await scene.FailAsync(SshFailure.LoginRefused);

        Assert.Contains("gssapi-with-mic, hostbased", e.Message, StringComparison.Ordinal);
        Assert.Null(e.Mismatch);
    }

    /// <summary>Each refused key counts against the host's limit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_is_offered_once_also_when_the_agent_has_it_too(bool accepted)
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key, key);
        await using var scene = new LoginScene
        {
            Credentials = [new SshAgentCredential(), new SshSignerCredential(key)],
            Agent = agent,
        };
        await scene.StartAsync(LoginScene.PublicKey);
        var query = await scene.ReadQueryAsync();
        if (accepted)
        {
            await scene.AcceptKeyAsync(query);
            await scene.ReadSignedAsync();
            await scene.AcceptPartAsync(LoginScene.PublicKey);
        }
        else
        {
            await scene.RefuseAsync(LoginScene.PublicKey);
        }

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    /// <summary>The user refused in the agent. The same key from elsewhere can still sign.</summary>
    [Fact]
    public async Task A_key_that_did_not_sign_is_offered_again_from_elsewhere()
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key)
        {
            Answer = request =>
                Task.FromResult(
                    request[0] == ScriptedAgent.SignRequest
                        ? ScriptedAgent.Message(ScriptedAgent.Failure)
                        : null
                ),
        };
        await using var scene = new LoginScene
        {
            Credentials = [new SshAgentCredential(), new SshSignerCredential(key)],
            Agent = agent,
        };
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await scene.ReadSignedAsync();

        await scene.SucceedAsync();

        Assert.Single(key.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_attempts_have_an_end_when_the_host_sets_none(bool partial)
    {
        var keys = Enumerable.Range(0, 70).Select(_ => TestKey.Ecdsa()).ToArray();
        await using var agent = new ScriptedAgent(keys);
        await using var scene = new LoginScene
        {
            Credentials = [new SshAgentCredential()],
            Agent = agent,
        };
        await scene.StartAsync(LoginScene.PublicKey);

        for (var i = 0; i < 64; i++)
        {
            await scene.ReadQueryAsync();
            await (
                partial
                    ? scene.AcceptPartAsync(LoginScene.PublicKey)
                    : scene.RefuseAsync(LoginScene.PublicKey)
            );
        }

        await scene.FailAsync(SshFailure.LoginRefused);
        Array.ForEach(keys, key => key.Dispose());
    }

    /// <summary>A host ends the connection when it has seen too many wrong passwords.</summary>
    [Theory]
    [InlineData(true, SshFailure.LoginRefused)]
    [InlineData(false, SshFailure.ConnectionLost)]
    public async Task A_goodbye_after_a_refusal_is_a_refused_login(
        bool refused,
        SshFailure expected
    )
    {
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions { Passwords = ["wrong", "wrong"], Trust = Once },
        };
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        if (refused)
        {
            await scene.RefuseAsync(LoginScene.Password);
            await scene.ReadAsync();
        }
        await scene.Host.SendAsync([
            MessageType.Disconnect,
            0,
            0,
            0,
            2,
            .. Wired.Strings("Too many\nfailures"u8.ToArray(), []),
        ]);

        var e = await scene.FailAsync(expected);

        Assert.DoesNotContain('\n', e.Message);
    }

    [Fact]
    public async Task A_host_that_hangs_up_is_a_lost_connection_after_a_refusal_too()
    {
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions { Passwords = ["wrong", "wrong"], Trust = Once },
        };
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.RefuseAsync(LoginScene.Password);
        await scene.ReadAsync();
        scene.Host.HangUp();

        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());

        Assert.Equal(SshFailure.ConnectionLost, e.Failure);
    }

    private static ValueTask<SshTrust> Once(SshHostKey key, CancellationToken cancel) =>
        ValueTask.FromResult(SshTrust.Once);
}
