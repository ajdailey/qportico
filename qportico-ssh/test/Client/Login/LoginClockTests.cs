using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>What counts against the time of a login, and every way a wait for the user can end.</summary>
public sealed class LoginClockTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan _long = TimeSpan.FromHours(1);

    private readonly ManualTime _time = new();

    [Fact]
    public async Task The_clock_stands_still_while_the_user_answers()
    {
        await using var scene = new LoginScene
        {
            Time = _time,
            Timeout = _limit,
            Credentials = [new SshPasswordCredential(), new SshInteractiveCredential()],
            Questions = new Questions
            {
                Trust = (_, _) =>
                {
                    _time.Advance(_long);
                    return ValueTask.FromResult(SshTrust.Once);
                },
                Password = _ =>
                {
                    _time.Advance(_long);
                    return Questions.TypedAsync("right");
                },
                Answer = _ =>
                {
                    _time.Advance(_long);
                    return ["code"];
                },
            },
        };
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.AcceptPartAsync(LoginScene.Interactive);
        await scene.ReadAsync();
        await scene.Host.SendAsync(LoginScene.Ask("", "", "Code"));
        await scene.ReadAnswersAsync();

        await scene.SucceedAsync();
    }

    [Fact]
    public async Task The_clock_stands_still_while_a_signer_signs()
    {
        using var key = TestKey.Ecdsa();
        key.Answer = (algorithm, data, _) =>
        {
            _time.Advance(TimeSpan.FromSeconds(119));
            return Task.FromResult<byte[]?>(key.Sign(algorithm, data));
        };
        await using var scene = Create(new SshSignerCredential(key));
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await scene.ReadSignedAsync();

        await scene.SucceedAsync();
    }

    /// <summary>The agent can ask the user, but it is not waited for without end.</summary>
    [Theory]
    [InlineData(119, true)]
    [InlineData(120, false)]
    public async Task An_agent_has_two_minutes_for_a_signature(int seconds, bool inTime)
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key);
        agent.Answer = async request =>
        {
            if (request[0] == ScriptedAgent.SignRequest)
            {
                _time.Advance(TimeSpan.FromSeconds(seconds));
                if (!inTime)
                {
                    await Task.Delay(Timeout.Infinite, agent.Released);
                }
            }
            return null;
        };
        await using var scene = new LoginScene
        {
            Time = _time,
            Timeout = _limit,
            Agent = agent,
            Credentials = [new SshAgentCredential(), new SshPasswordCredential()],
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());

        var request = await scene.ReadAsync();

        Assert.Equal(inTime ? LoginScene.PublicKey : LoginScene.Password, request.Method);
        await scene.SucceedAsync();
    }

    /// <summary>The user is not asked while the agent lists its keys.</summary>
    [Fact]
    public async Task An_agent_that_lists_slowly_is_left_out_and_its_time_counts()
    {
        await using var agent = new ScriptedAgent(Array.Empty<TestKey>());
        agent.Answer = async _ =>
        {
            _time.Advance(TimeSpan.FromSeconds(10));
            await Task.Delay(Timeout.Infinite, agent.Released);
            return null;
        };
        await using var scene = new LoginScene
        {
            Time = _time,
            Timeout = _limit,
            Agent = agent,
            Credentials = [new SshAgentCredential(), new SshPasswordCredential()],
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        Assert.Equal("right", (await scene.ReadAsync()).Password);

        _time.Advance(TimeSpan.FromSeconds(5));

        await scene.FailAsync(SshFailure.TimedOut);
    }

    [Fact]
    public async Task A_host_cannot_extend_the_time()
    {
        await using var scene = Create(new SshPasswordCredential());
        await scene.StartAsync();
        for (var i = 0; i < 14; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await scene.Host.SendAsync(LoginScene.Banner($"{i}"));
        }
        await scene.RefuseAsync(LoginScene.Password);
        await scene.ReadAsync();
        Assert.False(scene.Login.IsCompleted);

        _time.Advance(TimeSpan.FromSeconds(1));

        var e = await scene.FailAsync(SshFailure.TimedOut);
        Assert.Equal(_limit, e.Limit);
    }

    [Theory]
    [InlineData("greeting")]
    [InlineData("exchange")]
    [InlineData("service")]
    public async Task A_silent_host_has_only_the_time_of_the_login(string step)
    {
        await using var scene = Create();
        scene.Begin();
        if (step != "greeting")
        {
            await scene.Host.StartAsync();
        }
        if (step == "service")
        {
            await scene.Host.ReplyAsync();
            await scene.Host.NewKeysAsync();
            await scene.Host.ReadAsync(MessageType.ServiceRequest);
        }
        else
        {
            await _time.TimerMade.Bounded();
        }

        _time.Advance(_limit);

        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
        Assert.Equal(SshFailure.TimedOut, e.Failure);
        Assert.Equal(_limit, e.Limit);
    }

    /// <summary>The question ends, and an answer that still comes is cleared.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_after_the_end_is_cleared(bool canceled)
    {
        using var cancel = new CancellationTokenSource();
        var asked = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var answer = new TaskCompletionSource<SecretText?>();
        await using var scene = new LoginScene
        {
            Cancel = cancel.Token,
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Password = token =>
                {
                    asked.SetResult(token);
                    return answer.Task;
                },
            },
        };
        await scene.StartAsync(LoginScene.Password);
        var question = await asked.Task.Bounded();

        if (canceled)
        {
            await cancel.CancelAsync();
            var e = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                scene.Login.Bounded()
            );
            Assert.Equal(cancel.Token, e.CancellationToken);
        }
        else
        {
            scene.Host.HangUp();
            var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
            Assert.Equal(SshFailure.ConnectionLost, e.Failure);
        }

        // The question's window closes.
        Assert.True(question.IsCancellationRequested);
        using var late = scene.Questions.Give("late");
        answer.SetResult(late);
        Assert.Throws<ObjectDisposedException>(() => late.Span.Length);
    }

    [Fact]
    public async Task A_host_that_hangs_up_ends_the_question_for_a_passphrase()
    {
        using var folder = new TemporaryFolder();
        KeyFiles.Write(folder.File("key"), PemFiles.Create("nistP256", "pkcs8 aes").Text);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var scene = new LoginScene
        {
            Credentials = [new SshKeyFileCredential(folder.File("key"))],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Passphrase = async token =>
                {
                    asked.SetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return null;
                },
            },
        };
        await scene.StartAsync(LoginScene.PublicKey);
        await asked.Task.Bounded();

        scene.Host.HangUp();

        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
        Assert.Equal(SshFailure.ConnectionLost, e.Failure);
        // It is not the file's fault.
        Assert.Empty(scene.Log.Warnings);
    }

    /// <summary>The reason came before the end, and the question kept it from being read.</summary>
    [Fact]
    public async Task A_goodbye_during_a_question_is_still_read()
    {
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Password = async token =>
                {
                    if (++count > 1)
                    {
                        second.SetResult();
                        await Task.Delay(Timeout.Infinite, token);
                    }
                    return new SecretText("wrong");
                },
            },
        };
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.RefuseAsync(LoginScene.Password);
        await second.Task.Bounded();
        await scene.Host.SendAsync([
            MessageType.Disconnect,
            0,
            0,
            0,
            2,
            .. Wired.Strings("Too many failures"u8.ToArray(), []),
        ]);
        scene.Host.HangUp();

        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());

        Assert.Equal(SshFailure.LoginRefused, e.Failure);
        Assert.Contains("Too many failures", e.Message, StringComparison.Ordinal);
    }

    /// <summary>A connection made in the moment of a cancel belongs to nobody.</summary>
    [Fact]
    public async Task A_cancel_before_the_start_connects_to_nothing()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await using var scene = new LoginScene { Cancel = cancel.Token };
        scene.Begin();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scene.Login.Bounded());

        Assert.Equal(0, scene.Dials);
    }

    [Fact]
    public async Task Weak_algorithms_and_a_required_hybrid_are_refused_before_connecting()
    {
        await using var scene = new LoginScene
        {
            AllowWeak = true,
            Required = KeyExchangeProtection.HybridPostQuantum,
        };
        scene.Begin();

        await Assert.ThrowsAsync<ArgumentException>(() => scene.Login.Bounded());

        Assert.Equal(0, scene.Dials);
    }

    private LoginScene Create(params SshCredential[] credentials) =>
        new()
        {
            Time = _time,
            Timeout = _limit,
            Credentials = credentials,
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
}
