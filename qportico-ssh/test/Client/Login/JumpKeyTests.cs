using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>A jump host and the destination that name one protected key file.</summary>
public sealed class JumpKeyTests : IDisposable
{
    private const string _algorithm = "ecdsa-sha2-nistp256";
    private const string _behind = "other@destination.invalid:2022";

    private readonly TemporaryFolder _folder = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly ManualTime _time = new();
    private readonly byte[] _publicKey;

    public JumpKeyTests()
    {
        (var text, _publicKey) = PemFiles.Create("nistP256", "pkcs8 aes");
        KeyFiles.Write(KeyPath, text);
        // The host is then asked before the user.
        File.WriteAllText(KeyPath + ".pub", PublicKey.Parse(_publicKey).Line + "\n");
    }

    private string KeyPath => _folder.File("key");

    private string KnownHosts => _folder.File("known_hosts");

    public void Dispose()
    {
        _cancel.Dispose();
        _folder.Dispose();
    }

    /// <summary>The file is read once: what lies there later is another key, or none.</summary>
    [Fact]
    public async Task One_passphrase_serves_both_hosts()
    {
        await using var scene = Scene([PemFiles.Passphrase]);
        await UnlockAsync(scene);
        File.Delete(KeyPath);

        await SignBehindAsync(scene);
        await scene.Destination.SendAsync([MessageType.LoginSuccess]);
        (await scene.Way.Login.Bounded()).Dispose();

        Assert.Equal([$"passphrase 1 key and for {_behind}"], Passphrases(scene));
    }

    /// <summary>
    /// Every way out clears the key, which was in memory until then. An open connection has only the keys of its own.
    /// </summary>
    [Theory]
    [InlineData("success")]
    [InlineData("refusal")]
    [InlineData("cancel")]
    [InlineData("timeout")]
    [InlineData("destination lost")]
    [InlineData("jump host lost")]
    [InlineData("other host key")]
    [InlineData("second connection")]
    public async Task Nothing_is_left_of_the_key_after(string end)
    {
        byte[] number;
        using (var text = await KeyFiles.ReadTextAsync(KeyPath))
        using (var key = KeyFiles.Read(text, PemFiles.Passphrase))
        {
            number = [.. Assert.Single(SecretWatch.Held(key, [])).Array];
        }
        var trust = end == "other host key" ? SshTrust.No : SshTrust.Once;
        await using var scene = Scene([PemFiles.Passphrase], trust);
        if (end == "second connection")
        {
            KnowOtherKey(scene);
        }
        using var watch = scene.Way.Watch();
        await UnlockAsync(scene);
        Assert.True(HasKey());

        await EndAsync();

        await scene.Way.Workers.IdleAsync();
        Assert.False(HasKey());
        Assert.Single(Passphrases(scene));
        Assert.All(scene.Way.Questions.Jumps[22].Texts, each =>
            Assert.All(each, one => Assert.Equal('\0', one))
        );

        bool HasKey() => watch.Made.Any(each => each.AsSpan().IndexOf(number) >= 0);

        async Task EndAsync()
        {
            switch (end)
            {
                case "success":
                    await SignBehindAsync(scene);
                    Assert.True(HasKey());
                    await scene.Destination.SendAsync([MessageType.LoginSuccess]);
                    var login = await scene.Way.Login.Bounded();
                    Assert.False(HasKey());
                    login.Dispose();
                    await login.Way!.DisposeAsync().AsTask().Bounded();
                    return;
                case "refusal":
                    await SignBehindAsync(scene);
                    await RefuseAsync(scene, "none-left");
                    break;
                case "cancel":
                    await AskBehindAsync(scene);
                    await _cancel.CancelAsync();
                    break;
                case "timeout":
                    await AskBehindAsync(scene);
                    _time.Advance(TestSettings.Bound);
                    break;
                case "destination lost":
                    await scene.SendAsync(MessageType.ChannelClose, await AskBehindAsync(scene));
                    break;
                case "jump host lost":
                    await AskBehindAsync(scene);
                    scene.Jump.HangUp();
                    break;
                case "other host key":
                    await PassOnAsync(scene);
                    await scene.Destination.StartAsync();
                    await scene.Destination.ReplyAsync();
                    break;
                default:
                    await PassOnAsync(scene);
                    await scene.Destination.StartAsync();
                    await scene.Destination.ReplyAsync();
                    await scene.ChannelClosed.Bounded();
                    await Wait.Until(() => scene.Seen.Contains(MessageType.ChannelOpen));
                    // The same key is there for the second connection.
                    Assert.True(HasKey());
                    await _cancel.CancelAsync();
                    break;
            }
            await Assert.ThrowsAnyAsync<Exception>(() => scene.Way.Login.Bounded());
        }
    }

    /// <summary>The destination asks for itself, as without a jump host, and names no other host.</summary>
    [Theory]
    [InlineData(null, 1)]
    [InlineData("mock-wrong", 3)]
    public async Task A_passphrase_that_did_not_unlock_the_key_is_not_remembered(
        string? typed,
        int questions
    )
    {
        await using var scene = Scene([typed, typed, typed], mine: [PemFiles.Passphrase]);
        await scene.Way.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.Way.ReadQueryAsync();
        await scene.Way.AcceptKeyAsync(_algorithm, _publicKey);
        Assert.Equal("mock", (await scene.Way.ReadAsync()).Password);
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);

        await SignBehindAsync(scene);

        Assert.Equal(questions, Passphrases(scene).Count());
        Assert.Equal(["passphrase 1 key"], scene.Way.Questions.Asked.Where(IsPassphrase));
    }

    /// <summary>The jump host has refused the key before the user was asked, so the destination's question is the first.</summary>
    [Fact]
    public async Task A_key_the_jump_host_does_not_take_is_asked_for_at_the_destination()
    {
        await using var scene = Scene([], mine: [PemFiles.Passphrase]);
        await scene.Way.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.Way.ReadQueryAsync();
        await scene.Way.RefuseAsync(LoginScene.Password);
        Assert.Equal("mock", (await scene.Way.ReadAsync()).Password);
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);

        await SignBehindAsync(scene);

        Assert.Empty(Passphrases(scene));
        Assert.Equal(["passphrase 1 key"], scene.Way.Questions.Asked.Where(IsPassphrase));
    }

    /// <summary>The key file is a setting of each host. The destination here has a password only.</summary>
    [Fact]
    public async Task A_destination_that_does_not_name_the_file_gets_no_key()
    {
        await using var scene = Scene([PemFiles.Passphrase], behind: [new SshPasswordCredential()]);
        using var watch = scene.Way.Watch();
        await UnlockAsync(scene);
        await PassOnAsync(scene);
        await scene.Destination.PlayAsync();
        await scene.Destination.ReadAsync(MessageType.LoginRequest);
        await RefuseAsync(scene, LoginScene.PublicKey);

        await Assert.ThrowsAsync<SshException>(() => scene.Way.Login.Bounded());

        Assert.Equal(["passphrase 1 key"], Passphrases(scene));
    }

    private static IEnumerable<string> Passphrases(JumpScene scene) =>
        scene.Way.Questions.Jumps[22].Asked.Where(IsPassphrase);

    private static bool IsPassphrase(string asked) =>
        asked.StartsWith("passphrase", StringComparison.Ordinal);

    /// <summary>Has the user in at the jump host with the key.</summary>
    private async Task UnlockAsync(JumpScene scene)
    {
        await scene.Way.StartAsync(LoginScene.PublicKey);
        Assert.Equal(_publicKey, (await scene.Way.ReadQueryAsync()).Key);
        await scene.Way.AcceptKeyAsync(_algorithm, _publicKey);
        await scene.Way.ReadSignedAsync();
        await scene.Jump.SendAsync([MessageType.LoginSuccess]);
    }

    private static async Task<uint> PassOnAsync(JumpScene scene)
    {
        var number = (await scene.ReadOpenAsync()).Sender;
        await scene.ConfirmAsync(number);
        scene.Relay(number);
        return number;
    }

    /// <summary>Plays the destination until it was asked about the key.</summary>
    private async Task<uint> AskBehindAsync(JumpScene scene)
    {
        var number = await PassOnAsync(scene);
        await scene.Destination.PlayAsync();
        await scene.Destination.ReadAsync(MessageType.LoginRequest);
        await RefuseAsync(scene, LoginScene.PublicKey);
        var query = await scene.Destination.ReadAsync(MessageType.LoginRequest);
        Assert.True(query.AsSpan().IndexOf(_publicKey) >= 0);
        return number;
    }

    /// <summary>The same, and has it take a signature.</summary>
    private async Task SignBehindAsync(JumpScene scene)
    {
        await AskBehindAsync(scene);
        await scene.Destination.SendAsync([
            MessageType.PublicKeyOk,
            .. Wired.Strings(System.Text.Encoding.ASCII.GetBytes(_algorithm), _publicKey),
        ]);
        var signed = await scene.Destination.ReadAsync(MessageType.LoginRequest);
        // The signature comes last.
        var at = signed.AsSpan().LastIndexOf(System.Text.Encoding.ASCII.GetBytes(_algorithm));
        Assert.True(signed.Length - at > 64);
    }

    private static Task RefuseAsync(JumpScene scene, string method) =>
        scene.Destination.SendAsync([
            MessageType.LoginFailure,
            .. Wired.Strings(System.Text.Encoding.ASCII.GetBytes(method)),
            0,
        ]);

    /// <summary>A key and an authority are known for the destination, so it is asked for its certificate.</summary>
    private void KnowOtherKey(JumpScene scene)
    {
        using var known = new ScriptedHost();
        File.WriteAllText(
            KnownHosts,
            $"@cert-authority * {PublicKey.Parse(scene.Jump.OwnKey).Line}\n"
                + $"[{JumpScene.Name}]:{JumpScene.Port} {PublicKey.Parse(known.OwnKey).Line}\n"
        );
    }

    private JumpScene Scene(
        string?[] typed,
        SshTrust trust = SshTrust.Once,
        string?[]? mine = null,
        SshCredential[]? behind = null
    ) =>
        new()
        {
            Way = new LoginScene
            {
                Time = _time,
                Questions = new Questions
                {
                    Trust = (_, _) => ValueTask.FromResult(trust),
                    Passphrases = mine ?? [],
                    Jumps = new()
                    {
                        [22] = new Questions
                        {
                            Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                            Passphrases = typed,
                            Passwords = ["mock"],
                        },
                    },
                },
                Credentials = [new SshKeyFileCredential(KeyPath), new SshPasswordCredential()],
                Cancel = _cancel.Token,
                Change = jump =>
                    JumpScene.Behind(jump, behind ?? [new SshKeyFileCredential(KeyPath)]) with
                    {
                        KnownHosts = [KnownHosts],
                    },
            },
        };
}
