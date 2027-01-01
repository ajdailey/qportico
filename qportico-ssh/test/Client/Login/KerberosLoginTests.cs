using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Kerberos;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>The login by a Kerberos ticket (RFC 4462 Sec 3), with tickets the test plays.</summary>
public sealed class KerberosLoginTests
{
    private const string _method = "gssapi-with-mic";

    private readonly ManualTime _time = new();

    [Fact]
    public async Task Each_side_sends_one_token_and_the_code_binds_them_to_the_connection()
    {
        var kerberos = new ScriptedKerberos();
        await using var scene = Create(kerberos);
        await scene.StartAsync(_method);
        await AcceptMechanismAsync(scene);

        await ReadProofAsync(scene);
        await scene.SucceedAsync();

        Assert.Equal(["mock.example"], kerberos.Hosts);
        byte[] expected =
        [
            .. Wired.Strings(scene.Host.SessionId),
            MessageType.LoginRequest,
            .. Wired.Strings(
                "someone"u8.ToArray(),
                "ssh-connection"u8.ToArray(),
                Encoding.ASCII.GetBytes(_method)
            ),
        ];
        Assert.Equal(expected, kerberos.Message);
        // The one about the host's key.
        Assert.Single(scene.Questions.Asked);
    }

    /// <summary>The host never learns that there was a try, and no attempt is lost.</summary>
    [Fact]
    public async Task Without_a_ticket_the_next_credential_has_its_turn_at_once()
    {
        await using var scene = Create(
            new ScriptedKerberos(() => throw new IOException("There is no ticket\nfor it"))
        );
        await scene.StartAsync(_method, LoginScene.Password);

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        await scene.SucceedAsync();

        Assert.Contains("Kerberos is not used: There is no ticket_for it", scene.Log.Lines);
        Assert.Empty(scene.Log.Warnings);
    }

    [Fact]
    public async Task A_host_that_does_not_list_it_costs_no_ticket()
    {
        var kerberos = new ScriptedKerberos();
        await using var scene = Create(kerberos);
        await scene.StartAsync(LoginScene.Password);

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        await scene.SucceedAsync();

        Assert.Empty(kerberos.Hosts);
    }

    [Fact]
    public async Task An_address_has_no_service()
    {
        var kerberos = new ScriptedKerberos();
        await using var scene = Create(kerberos, "192.0.2.1");
        await scene.StartAsync(_method, LoginScene.Password);

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        await scene.SucceedAsync();

        Assert.Empty(kerberos.Hosts);
    }

    [Theory]
    [InlineData("request", false)]
    [InlineData("token", true)]
    [InlineData("code", true)]
    public async Task A_refused_ticket_is_tried_once(string at, bool hasReason)
    {
        var kerberos = new ScriptedKerberos();
        await using var scene = Create(kerberos);
        await scene.StartAsync(_method, LoginScene.Password);
        switch (at)
        {
            case "request":
                Assert.Equal(_method, (await scene.ReadAsync()).Method);
                break;
            case "token":
                await AcceptMechanismAsync(scene);
                await ReadTokenAsync(scene);
                break;
            default:
                await AcceptMechanismAsync(scene);
                await ReadProofAsync(scene);
                break;
        }
        if (hasReason)
        {
            await scene.Host.SendAsync(Error("clock\u001B[2J\nskew"));
            await scene.Host.SendAsync([
                MessageType.KerberosErrorToken,
                .. Wired.Strings("mock"u8.ToArray()),
            ]);
        }

        await scene.RefuseAsync(_method, LoginScene.Password);

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        await scene.SucceedAsync();
        Assert.Single(kerberos.Hosts);
        Assert.Equal(
            hasReason ? ["The host does not take the ticket (851968, 7): clock_[2J_skew"] : [],
            scene.Log.Lines.Where(line =>
                line.Contains("take the ticket", StringComparison.Ordinal)
            )
        );
    }

    /// <summary>A code would log in at a host that is not the ticket's.</summary>
    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 6, 8 })]
    public async Task A_host_that_does_not_prove_its_name_gets_no_code(byte[] answer)
    {
        await using var scene = Create(new ScriptedKerberos());
        await scene.StartAsync(_method, LoginScene.Password);
        await AcceptMechanismAsync(scene);

        await AnswerTokenAsync(scene, answer);

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        await scene.SucceedAsync();
        Assert.Equal(
            ["The host did not prove its name by Kerberos: mock reason"],
            scene.Log.Warnings
        );
    }

    [Fact]
    public async Task After_a_part_of_the_login_the_ticket_is_not_used_again()
    {
        var kerberos = new ScriptedKerberos();
        await using var scene = Create(kerberos);
        await scene.StartAsync(_method);
        await AcceptMechanismAsync(scene);
        await ReadProofAsync(scene);

        await scene.AcceptPartAsync(_method, LoginScene.Password);

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        await scene.SucceedAsync();
        Assert.Single(kerberos.Hosts);
    }

    [Theory]
    [InlineData("other mechanism")]
    [InlineData("more mechanisms")]
    [InlineData("success for a question")]
    public async Task A_wrong_answer_to_the_request_gets_no_token(string kind)
    {
        await using var scene = Create(new ScriptedKerberos());
        await scene.StartAsync(_method);
        Assert.Equal(_method, (await scene.ReadAsync()).Method);
        var mechanism = LoginRequests.KerberosMechanism.ToArray();

        await scene.Host.SendAsync(
            kind switch
            {
                // SPNEGO.
                "other mechanism" =>
                [
                    60,
                    .. Wired.Strings([0x06, 0x06, 0x2B, 0x06, 0x01, 0x05, 0x05, 0x02]),
                ],
                "more mechanisms" => [60, .. Wired.Strings(mechanism, mechanism)],
                _ => Error("too early"),
            }
        );

        await scene.FailAsync(SshFailure.Other);
    }

    [Theory]
    [InlineData("two errors")]
    [InlineData("two error tokens")]
    [InlineData("token")]
    [InlineData("mechanism again")]
    public async Task A_message_out_of_place_ends_the_login(string kind)
    {
        await using var scene = Create(new ScriptedKerberos());
        await scene.StartAsync(_method);
        await AcceptMechanismAsync(scene);
        await ReadProofAsync(scene);
        byte[] token = Wired.Strings("mock"u8.ToArray());

        foreach (
            var message in kind switch
            {
                "two errors" => new byte[][] { Error("one"), Error("two") },
                "two error tokens" =>
                [
                    [65, .. token],
                    [65, .. token],
                ],
                "token" =>
                [
                    [61, .. token],
                ],
                _ =>
                [
                    [60, .. Wired.Strings(LoginRequests.KerberosMechanism.ToArray())],
                ],
            }
        )
        {
            await scene.Host.SendAsync(message);
        }

        await scene.FailAsync(SshFailure.Other);
    }

    /// <summary>The library cannot be stopped. The login's own time stands still meanwhile.</summary>
    [Fact]
    public async Task A_realm_that_does_not_answer_costs_ten_seconds()
    {
        using var release = new ManualResetEvent(false);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var kerberos = Blocked(asked, release);
        await using var scene = Create(kerberos, timeout: TimeSpan.FromSeconds(5));
        await scene.StartAsync(_method, LoginScene.Password);
        await asked.Task.Bounded();
        _time.Advance(TimeSpan.FromSeconds(9));
        Assert.Empty(scene.Log.Warnings);

        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        Assert.Equal(["Kerberos is not used: no answer within 10 s"], scene.Log.Warnings);
        await scene.SucceedAsync();
        release.Set();
        await ClearedAsync(await kerberos.Opened.Bounded());
    }

    [Theory]
    [InlineData("hangs up")]
    [InlineData("cancels")]
    public async Task The_end_of_the_login_ends_the_wait(string end)
    {
        using var release = new ManualResetEvent(false);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();
        var kerberos = Blocked(asked, release);
        await using var scene = Create(kerberos, cancel: cancel.Token);
        await scene.StartAsync(_method, LoginScene.Password);
        await asked.Task.Bounded();

        if (end == "cancels")
        {
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scene.Login.Bounded());
        }
        else
        {
            scene.Host.HangUp();
            var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
            Assert.Equal(SshFailure.ConnectionLost, e.Failure);
        }

        Assert.Empty(scene.Log.Warnings);
        release.Set();
        await ClearedAsync(await kerberos.Opened.Bounded());
    }

    [Theory]
    [InlineData("success")]
    [InlineData("refusal")]
    [InlineData("lost")]
    [InlineData("broken rule")]
    public async Task Nothing_of_the_token_is_left_after(string end)
    {
        await using var scene = Create(new ScriptedKerberos());
        using var watch = scene.Watch();
        await scene.StartAsync(_method);
        await AcceptMechanismAsync(scene);
        await ReadProofAsync(scene);
        // The token was in memory, or this test shows nothing.
        Assert.True(watch.HoldsAnything);

        switch (end)
        {
            case "success":
                (await scene.SucceedAsync()).Dispose();
                break;
            case "refusal":
                await scene.RefuseAsync("none-left");
                await scene.FailAsync(SshFailure.LoginRefused);
                break;
            case "lost":
                scene.Host.HangUp();
                await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
                break;
            default:
                await scene.Host.SendAsync([61, .. Wired.Strings("mock"u8.ToArray())]);
                await scene.FailAsync(SshFailure.Other);
                break;
        }

        Assert.False(watch.HoldsAnything);
    }

    /// <summary>A late result is cleared on another thread, after the worker has ended.</summary>
    private static async Task ClearedAsync(IKerberosContext context)
    {
        using var bound = new CancellationTokenSource(TestSettings.Bound);
        while (Record.Exception(() => context.Token.Array) is not ObjectDisposedException)
        {
            await Task.Delay(10, bound.Token);
        }
    }

    private static ScriptedKerberos Blocked(TaskCompletionSource asked, ManualResetEvent release) =>
        new(() =>
        {
            asked.SetResult();
            release.WaitOne(TestSettings.Bound);
        });

    private static byte[] Error(string text) =>
        [
            MessageType.KerberosError,
            0,
            13,
            0,
            0,
            0,
            0,
            0,
            7,
            .. Wired.Strings(Encoding.UTF8.GetBytes(text), "en"u8.ToArray()),
        ];

    private static async Task AcceptMechanismAsync(LoginScene scene)
    {
        Assert.Equal(_method, (await scene.ReadAsync()).Method);
        await scene.Host.SendAsync([
            MessageType.KerberosResponse,
            .. Wired.Strings(LoginRequests.KerberosMechanism.ToArray()),
        ]);
    }

    /// <summary>Reads the client's token, and answers it.</summary>
    private static async Task AnswerTokenAsync(LoginScene scene, byte[]? answer = null)
    {
        await ReadTokenAsync(scene);
        await scene.Host.SendAsync([61, .. Wired.Strings(answer ?? ScriptedKerberos.Answer)]);
    }

    private static async Task ReadTokenAsync(LoginScene scene) =>
        Assert.Equal(
            [61, .. Wired.Strings(ScriptedKerberos.Token)],
            await scene.Host.ReadAsync(MessageType.KerberosToken)
        );

    private static async Task ReadProofAsync(LoginScene scene)
    {
        await AnswerTokenAsync(scene);
        Assert.Equal(
            [66, .. Wired.Strings(ScriptedKerberos.Mic)],
            await scene.Host.ReadAsync(MessageType.KerberosMic)
        );
    }

    /// <summary>The system's library looks the host up on the local network, past the proxy.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task With_a_proxy_no_ticket_is_asked_for_and_the_failure_says_so(bool hostEnds)
    {
        var kerberos = new ScriptedKerberos();
        await using var scene = Create(
            kerberos,
            isProxied: true,
            passwords: hostEnds ? ["wrong", "wrong"] : ["wrong"]
        );
        await scene.StartAsync(_method, LoginScene.Password);

        Assert.Equal(LoginScene.Password, (await scene.ReadAsync()).Method);
        await scene.RefuseAsync(_method, LoginScene.Password);
        if (hostEnds)
        {
            await scene.ReadAsync();
            await scene.Host.SendAsync([
                MessageType.Disconnect,
                0,
                0,
                0,
                2,
                .. Wired.Strings("Too many failures"u8.ToArray(), []),
            ]);
        }

        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
        Assert.Equal((SshFailure.LoginRefused, true), (e.Failure, e.HasSkippedKerberos));
        Assert.Empty(kerberos.Hosts);
        Assert.Contains(
            "Kerberos is not used: it would show the host's name past the route",
            scene.Log.Lines
        );
    }

    [Fact]
    public async Task A_setting_of_its_own_allows_it_with_a_proxy()
    {
        var kerberos = new ScriptedKerberos();
        await using var scene = Create(kerberos, isProxied: true, isAllowed: true);
        await scene.StartAsync(_method);
        await AcceptMechanismAsync(scene);

        await ReadProofAsync(scene);
        await scene.SucceedAsync();

        Assert.Equal(["mock.example"], kerberos.Hosts);
    }

    /// <summary>Where it could not have helped, the proxy is no reason for the failure.</summary>
    [Theory]
    [InlineData("mock.example", LoginScene.Password)]
    [InlineData("192.0.2.7", _method, LoginScene.Password)]
    public async Task The_proxy_is_blamed_only_where_Kerberos_was_possible(
        string host,
        params string[] methods
    )
    {
        await using var scene = Create(new ScriptedKerberos(), host, isProxied: true);
        await scene.StartAsync(methods);
        await scene.ReadAsync();
        await scene.RefuseAsync(methods);

        Assert.False((await scene.FailAsync(SshFailure.LoginRefused)).HasSkippedKerberos);
    }

    private LoginScene Create(
        ScriptedKerberos kerberos,
        string host = "mock.example",
        TimeSpan? timeout = null,
        CancellationToken? cancel = null,
        bool isProxied = false,
        bool isAllowed = false,
        string[]? passwords = null
    ) =>
        new()
        {
            Route = isProxied ? new SshProxy(SshProxyKind.Http, "mock-proxy", 3128) : null,
            Between = stream =>
                isProxied ? new ProxiedStream(stream, "HTTP/1.1 200 \r\n\r\n") : stream,
            Name = host,
            Time = _time,
            Timeout = timeout ?? TestSettings.Bound,
            Cancel = cancel ?? CancellationToken.None,
            Kerberos = kerberos,
            Credentials =
            [
                new SshKerberosCredential { AllowWithRoute = isAllowed },
                new SshPasswordCredential(),
            ],
            Questions = new Questions
            {
                Passwords = passwords ?? ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
}
