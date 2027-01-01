using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Agent;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Logins over a jump host that does what it should, and how they end.</summary>
public sealed class JumpLoginTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly TaskCompletionSource _closed = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    private string KnownHosts => _folder.File("known_hosts");

    public void Dispose()
    {
        _cancel.Dispose();
        _folder.Dispose();
    }

    [Fact]
    public async Task The_jump_host_connects_to_the_destination_by_name()
    {
        var way = new Questions { Trust = OnceAsync };
        await using var scene = Scene(
            new Questions
            {
                Trust = OnceAsync,
                Jumps = new() { [22] = way },
            }
        );
        await scene.LogInAsync();
        var (number, target) = await scene.ReadOpenAsync();

        await scene.ConfirmAsync(number);
        scene.Relay(number);
        await scene.Destination.PlayAsync();
        var payload = await scene.Destination.ReadAsync(MessageType.LoginRequest);
        await scene.Destination.SendAsync([MessageType.LoginSuccess]);
        var login = await scene.Way.Login.Bounded();

        Assert.Equal((JumpScene.Name, JumpScene.Port), (target.Host, target.Port));
        Assert.Equal(("127.0.0.1", 0), (target.Origin, target.OriginPort));
        Assert.Equal("other", new WireReader(payload.AsSpan(1)).ReadText());
        Assert.Equal(
            PublicKey.FingerprintOf(scene.Destination.OwnKey),
            login.Protection.HostKey.Fingerprint
        );
        Assert.Contains(
            $"Connected to {JumpScene.Name} port {JumpScene.Port} through someone@mock.example:22",
            scene.Way.Log.Lines
        );
        Assert.Contains(
            "Jump host someone@mock.example:22: Its key exchange has no post-quantum protection: "
                + "curve25519-sha256",
            scene.Way.Log.Warnings
        );
        Assert.Equal("curve25519-sha256", Assert.Single(way.Protections).KeyExchange);
        // The connection has it for the destination.
        Assert.Empty(scene.Way.Questions.Protections);
    }

    /// <summary>A signature over SHA-1 there is weak, whatever the key exchange is.</summary>
    [Fact]
    public async Task Weak_algorithms_of_the_jump_host_are_told_once()
    {
        const string sha1 = "ssh-rsa";
        KeyFiles.Write(_folder.File("key"), PemFiles.Create("rsa", "pkcs8").Text);
        var way = new Questions { Trust = OnceAsync };
        await using var scene = new JumpScene
        {
            Way = new LoginScene
            {
                Questions = new Questions
                {
                    Trust = OnceAsync,
                    Jumps = new() { [22] = way },
                },
                Credentials = [new SshKeyFileCredential(_folder.File("key"))],
                SignatureAlgorithms = sha1,
                AllowWeak = true,
                Change = jump => JumpScene.Behind(jump),
            },
        };
        await scene.Way.StartAsync(LoginScene.PublicKey);
        await scene.Way.AcceptKeyAsync(await scene.Way.ReadQueryAsync());
        await scene.Way.ReadSignedAsync(allowSha1: true);
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);
        await scene.ReadOpenAsync();

        Assert.Equal(
            [new SshWeakness(SshAlgorithmKind.LoginSignature, sha1)],
            Assert.Single(way.Protections).Weak
        );
    }

    /// <summary>Each host gets the answers to its own questions, and never sees those of the other.</summary>
    [Fact]
    public async Task Each_host_gets_its_own_password()
    {
        var way = new Questions { Passwords = ["for the jump host"], Trust = OnceAsync };
        await using var scene = Scene(
            new Questions
            {
                Passwords = ["for the destination"],
                Trust = OnceAsync,
                Jumps = new() { [22] = way },
            },
            [new SshPasswordCredential()]
        );
        await scene.Way.StartAsync(LoginScene.Password);
        Assert.Equal("for the jump host", (await scene.Way.ReadAsync()).Password);
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);
        var number = (await scene.ReadOpenAsync()).Sender;
        await scene.ConfirmAsync(number);
        scene.Relay(number);
        await scene.Destination.PlayAsync();
        await scene.Destination.ReadAsync(MessageType.LoginRequest);
        await RefuseAsync(scene.Destination, LoginScene.Password);

        var request = await scene.Destination.ReadAsync(MessageType.LoginRequest);

        Assert.EndsWith(
            "for the destination",
            Encoding.UTF8.GetString(request),
            StringComparison.Ordinal
        );
        Assert.Equal(["trust", "password"], way.Asked.Select(FirstWord));
        Assert.Equal(["jump", "trust", "password"], scene.Way.Questions.Asked.Select(FirstWord));
    }

    /// <summary>The line names the destination as it does without a jump host.</summary>
    [Fact]
    public async Task The_destination_is_remembered_under_its_own_name()
    {
        await using var scene = Scene(
            new Questions { Jumps = new() { [22] = new Questions { Trust = OnceAsync } } },
            change: target => target with { KnownHosts = [KnownHosts] }
        );

        await scene.AskAsync();

        Assert.Equal(
            $"[{JumpScene.Name}]:{JumpScene.Port} {PublicKey.Parse(scene.Destination.OwnKey).Line}\n",
            await File.ReadAllTextAsync(KnownHosts, CancellationToken.None)
        );
    }

    /// <summary>The second connection for a certificate needs no second login on the jump host.</summary>
    [Fact]
    public async Task A_second_connection_goes_over_the_same_login()
    {
        using var known = new ScriptedHost();
        using var authority = new ScriptedHost();
        await File.WriteAllTextAsync(
            KnownHosts,
            $"@cert-authority * {PublicKey.Parse(authority.OwnKey).Line}\n"
                + $"[{JumpScene.Name}]:{JumpScene.Port} {PublicKey.Parse(known.OwnKey).Line}\n",
            CancellationToken.None
        );
        await using var scene = Scene(change: target => target with { KnownHosts = [KnownHosts] });
        var first = await scene.ReachAsync();
        await scene.Destination.StartAsync();
        await scene.Destination.ReplyAsync();
        await scene.ChannelClosed.Bounded();

        await Wait.Until(() => scene.Seen.Contains(MessageType.ChannelOpen));

        Assert.Equal(1, scene.Way.Dials);
        Assert.Equal(0u, first);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Kerberos_is_off_behind_a_jump_host_unless_allowed(bool isAllowed)
    {
        var tickets = new ScriptedKerberos();
        await using var scene = Scene(
            credentials: [new SshKerberosCredential()],
            kerberos: tickets,
            behind: new SshKerberosCredential { AllowWithRoute = isAllowed }
        );
        await scene.Way.StartAsync("gssapi-with-mic");
        // Its own way is a direct one, so its ticket is used.
        await scene.Way.ReadAsync();
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);
        var number = (await scene.ReadOpenAsync()).Sender;
        await scene.ConfirmAsync(number);
        scene.Relay(number);
        await scene.Destination.PlayAsync();
        await scene.Destination.ReadAsync(MessageType.LoginRequest);

        await RefuseAsync(scene.Destination, "gssapi-with-mic");

        if (isAllowed)
        {
            await scene.Destination.ReadAsync(MessageType.LoginRequest);
            return;
        }
        var e = await Assert.ThrowsAsync<SshException>(() => scene.Way.Login.Bounded());
        Assert.Equal((SshFailure.LoginRefused, true), (e.Failure, e.HasSkippedKerberos));
        Assert.Null(e.JumpHost);
        Assert.DoesNotContain(JumpScene.Name, tickets.Hosts);
    }

    /// <summary>The setting of the jump host itself counts for nothing: no program runs there.</summary>
    [Fact]
    public async Task A_jump_host_never_reaches_the_agent()
    {
        using var key = TestKey.Ecdsa();
        await using var agent = new ScriptedAgent(key);
        await using var scene = Scene(agent: agent, change: target =>
        {
            var jump = ((SshJump)target.Route!).Host;
            return target with
            {
                Route = new SshJump(jump with { AgentForwarding = new SshAgentForwarding() }),
            };
        });
        await scene.LogInAsync();
        await scene.ReadOpenAsync();

        await scene.SendAsync(
            (ref writer) =>
                new ChannelOpen
                {
                    Type = "auth-agent@openssh.com",
                    Sender = 7,
                    Window = 1 << 20,
                    MaximumPacket = 1 << 15,
                }.Write(ref writer)
        );

        await scene.Jump.ReadAsync(MessageType.ChannelOpenFailure);
        Assert.Empty(agent.Requests);
    }

    /// <summary>Closed from the inside out: a jump host that went first would cut the destination off.</summary>
    [Fact]
    public async Task The_end_goes_from_the_destination_to_the_jump_host()
    {
        await using var scene = Scene();
        var (connection, _) = await scene.ConnectAsync();
        var destination = scene.Destination.ReadToEndAsync();

        await connection.DisposeAsync().AsTask().Bounded();

        Assert.Equal([MessageType.Disconnect], await destination);
        await Wait.Until(() => scene.Seen.Contains(MessageType.Disconnect));
        Assert.Equal(
            [MessageType.ChannelClose, MessageType.Disconnect],
            scene.Seen.Where(each => each != MessageType.ChannelData)
        );
        await scene.Way.Workers.IdleAsync();
    }

    /// <summary>Each end leaves no task, no connection and no secret.</summary>
    [Theory]
    [InlineData("jump host asks")]
    [InlineData("channel opens")]
    [InlineData("destination asks")]
    [InlineData("destination refuses")]
    [InlineData("connected")]
    public async Task Nothing_is_left_behind(string when)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var scene = Scene(
            new Questions
            {
                Trust = async (_, cancel) =>
                {
                    if (when.EndsWith("asks", StringComparison.Ordinal))
                    {
                        asked.TrySetResult();
                        await Task.Delay(Timeout.Infinite, cancel);
                    }
                    return SshTrust.Once;
                },
                Jumps =
                    when == "destination asks"
                        ? new() { [22] = new Questions { Trust = OnceAsync } }
                        : [],
            }
        );
        using var watch = scene.Way.Watch();
        switch (when)
        {
            case "jump host asks":
                scene.Way.Begin();
                await scene.Jump.StartAsync();
                await scene.Jump.ReplyAsync();
                await asked.Task.Bounded();
                await _cancel.CancelAsync();
                break;
            case "channel opens":
                await scene.LogInAsync();
                await scene.ReadOpenAsync();
                await _cancel.CancelAsync();
                break;
            case "destination asks":
                await scene.ReachAsync();
                await scene.Destination.StartAsync();
                await scene.Destination.ReplyAsync();
                await asked.Task.Bounded();
                await _cancel.CancelAsync();
                break;
            case "destination refuses":
                await scene.AskAsync();
                await RefuseAsync(scene.Destination, LoginScene.Password);
                break;
            default:
                var (connection, _) = await scene.ConnectAsync();
                await connection.DisposeAsync().AsTask().Bounded();
                break;
        }

        if (when != "connected")
        {
            await Assert.ThrowsAnyAsync<Exception>(() => scene.Way.Login.Bounded());
        }
        await scene.Way.Workers.IdleAsync();
        await _closed.Task.Bounded();
        Assert.NotEmpty(watch.Made);
        Assert.False(watch.HoldsAnything);
    }

    private static ValueTask<SshTrust> OnceAsync(SshHostKey key, CancellationToken cancel) =>
        ValueTask.FromResult(SshTrust.Once);

    private static string FirstWord(string text) => text.Split(' ')[0];

    private static Task RefuseAsync(ScriptedHost host, string method) =>
        host.SendAsync([
            MessageType.LoginFailure,
            .. Wired.Strings(Encoding.ASCII.GetBytes(method)),
            0,
        ]);

    private JumpScene Scene(
        Questions? questions = null,
        SshCredential[]? credentials = null,
        ScriptedKerberos? kerberos = null,
        SshCredential? behind = null,
        IAgentEndpoint? agent = null,
        Func<SshTarget, SshTarget>? change = null
    ) =>
        new()
        {
            Way = new LoginScene
            {
                Questions = questions ?? new Questions { Trust = OnceAsync },
                Credentials = credentials ?? [],
                Kerberos = kerberos ?? new ScriptedKerberos(),
                Agent = agent,
                Cancel = _cancel.Token,
                Between = stream =>
                {
                    ((DuplexStream)stream).Closing = () => _closed.TrySetResult();
                    return stream;
                },
                Change = jump =>
                {
                    var target = JumpScene.Behind(
                        jump,
                        behind is null ? credentials ?? [] : [behind]
                    );
                    return change is null ? target : change(target);
                },
            },
        };
}
