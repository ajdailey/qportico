using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Signers and agents that do not answer: neither may hold a login.</summary>
public sealed class LateSignerTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(15);

    private readonly ManualTime _time = new();

    [Theory]
    [InlineData("hangs up")]
    [InlineData("cancels")]
    public async Task The_end_of_the_connection_ends_the_wait_for_a_signer(string end)
    {
        using var key = TestKey.Ecdsa();
        var asked = Asked();
        Never(key, asked);
        using var cancel = new CancellationTokenSource();
        await using var scene = Create(cancel.Token, new SshSignerCredential(key));
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        var token = await asked.Task.Bounded();

        await EndAsync(scene, cancel, end);

        Assert.True(token.IsCancellationRequested);
        // The key is not at fault.
        Assert.Empty(scene.Log.Warnings);
    }

    [Theory]
    [InlineData("hangs up")]
    [InlineData("cancels")]
    public async Task The_end_of_the_connection_ends_the_wait_for_the_agent(string end)
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        agent.Answer = async request =>
        {
            if (request[0] == ScriptedAgent.SignRequest)
            {
                asked.SetResult();
                await Task.Delay(Timeout.Infinite, agent.Released);
            }
            return null;
        };
        using var cancel = new CancellationTokenSource();
        await using var scene = new LoginScene
        {
            Time = _time,
            Timeout = _limit,
            Cancel = cancel.Token,
            Agent = agent,
            Credentials = [new SshAgentCredential(), new SshPasswordCredential()],
            Questions = new Questions { Trust = (_, _) => ValueTask.FromResult(SshTrust.Once) },
        };
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await asked.Task.Bounded();

        await EndAsync(scene, cancel, end);

        Assert.Empty(scene.Log.Warnings);
    }

    /// <summary>The signer can ask the user, but it is not waited for without end.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_signer_has_two_minutes(bool blocks)
    {
        using var key = TestKey.Ecdsa();
        using var release = new ManualResetEvent(false);
        var asked = Asked();
        if (blocks)
        {
            Block(key, asked, release);
        }
        else
        {
            Never(key, asked);
        }
        await using var scene = Create(
            CancellationToken.None,
            new SshSignerCredential(key),
            new SshPasswordCredential()
        );
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await asked.Task.Bounded();
        _time.Advance(TimeSpan.FromSeconds(119));
        Assert.Empty(scene.Log.Warnings);

        _time.Advance(TimeSpan.FromSeconds(1));

        // The next credential, while a signer that blocks still does.
        Assert.Equal("right", (await scene.ReadAsync()).Password);
        Assert.Equal(["A signer is not used: no answer within 120 s"], scene.Log.Warnings);
        await scene.SucceedAsync();
        release.Set();
    }

    /// <summary>What a signer hands out is its own, and it can write to it at any time.</summary>
    [Fact]
    public async Task A_signer_that_changes_its_public_key_changes_nothing()
    {
        using var key = TestKey.Ecdsa();
        var blob = key.Blob.ToArray();
        await using var scene = Create(CancellationToken.None, new SshSignerCredential(key));
        await scene.StartAsync();
        await scene.RefuseAsync(LoginScene.PublicKey);
        var query = await scene.ReadQueryAsync();
        key.Blob.AsSpan().Clear();
        await scene.AcceptKeyAsync(query);

        Assert.Equal(blob, query.Key);
        Assert.Equal(blob, (await scene.ReadSignedAsync()).Key);
        await scene.SucceedAsync();
    }

    /// <summary>The caller has given up, so nobody would take the connection.</summary>
    [Fact]
    public async Task A_cancel_right_after_the_success_closes_the_connection()
    {
        using var key = TestKey.Rsa();
        using var cancel = new CancellationTokenSource();
        await using var scene = new LoginScene
        {
            Cancel = cancel.Token,
            AllowWeak = true,
            SignatureAlgorithms = "ssh-rsa",
            Credentials = [new SshSignerCredential(key)],
            Questions = new Questions { Trust = (_, _) => ValueTask.FromResult(SshTrust.Once) },
        };
        // The last line of a login that has succeeded.
        scene.Log.Logged = line =>
        {
            if (line.EndsWith("ssh-rsa", StringComparison.Ordinal))
            {
                cancel.Cancel();
            }
        };
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await scene.ReadSignedAsync(allowSha1: true);
        await scene.Host.SendAsync([MessageType.LoginSuccess]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scene.Login.Bounded());

        Assert.True(cancel.IsCancellationRequested);
        Assert.Empty(await scene.Host.ReadToEndAsync());
    }

    /// <summary>The time runs out while the connection is closed.</summary>
    [Fact]
    public async Task A_reason_of_its_own_is_better_than_the_time_that_ran_out()
    {
        await using var scene = Create(CancellationToken.None, new SshPasswordCredential());
        scene.Host.Near.Closing = () => _time.Advance(TimeSpan.FromHours(1));
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();

        await scene.RefuseAsync("none-left");

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    private static async Task EndAsync(LoginScene scene, CancellationTokenSource cancel, string end)
    {
        if (end == "cancels")
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scene.Login.Bounded());
            return;
        }
        scene.Host.HangUp();
        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
        Assert.Equal(SshFailure.ConnectionLost, e.Failure);
    }

    private static TaskCompletionSource<CancellationToken> Asked() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The signer gives a task that never ends.</summary>
    private static void Never(TestKey key, TaskCompletionSource<CancellationToken> asked) =>
        key.Answer = (_, _, cancel) =>
        {
            asked.SetResult(cancel);
            return new TaskCompletionSource<byte[]?>().Task;
        };

    /// <summary>The signer blocks before it gives a task.</summary>
    private static void Block(
        TestKey key,
        TaskCompletionSource<CancellationToken> asked,
        ManualResetEvent release
    ) =>
        key.Answer = (_, _, cancel) =>
        {
            asked.SetResult(cancel);
            release.WaitOne(TestSettings.Bound);
            return Task.FromResult<byte[]?>(null);
        };

    private LoginScene Create(CancellationToken cancel, params SshCredential[] credentials) =>
        new()
        {
            Time = _time,
            Timeout = _limit,
            Cancel = cancel,
            Credentials = credentials,
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
}
