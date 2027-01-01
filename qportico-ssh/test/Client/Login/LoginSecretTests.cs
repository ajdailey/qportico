using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Looks at the bytes of each key, password and buffer after every way out of a login.</summary>
public sealed class LoginSecretTests
{
    /// <summary>The login has a key it has unlocked, and a password it has sent.</summary>
    [Theory]
    [InlineData("success")]
    [InlineData("refusal")]
    [InlineData("disconnect")]
    [InlineData("lost")]
    [InlineData("timeout")]
    [InlineData("cancel")]
    [InlineData("exception")]
    [InlineData("broken rule")]
    public async Task Nothing_is_left_after(string end)
    {
        using var folder = new TemporaryFolder();
        var (text, key) = PemFiles.Create("nistP256", "pkcs8 aes");
        KeyFiles.Write(folder.File("key"), text);
        using var cancel = new CancellationTokenSource();
        var time = new ManualTime();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var scene = new LoginScene
        {
            Time = time,
            Cancel = cancel.Token,
            Credentials =
            [
                new SshKeyFileCredential(folder.File("key")),
                new SshPasswordCredential(),
                new SshInteractiveCredential(),
            ],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Passphrases = [PemFiles.Passphrase],
                Passwords = ["mock-password"],
                NewPasswords = ["mock-new"],
                Answer = _ =>
                    end == "exception"
                        ? throw new InvalidOperationException("no window")
                        : ["mock-code"],
            },
        };
        using var watch = scene.Watch();
        await scene.StartAsync(LoginScene.PublicKey);
        Assert.Equal(key, (await scene.ReadQueryAsync()).Key);
        await scene.AcceptKeyAsync("ecdsa-sha2-nistp256", key);
        await scene.ReadSignedAsync();
        // A private key was in memory, or this test shows nothing.
        Assert.True(watch.HoldsAnything);
        if (end is "refusal")
        {
            await scene.RefuseAsync(LoginScene.Password);
        }
        else
        {
            await scene.AcceptPartAsync(LoginScene.Password);
        }
        Assert.Equal("mock-password", (await scene.ReadAsync()).Password);
        await scene.Host.SendAsync([MessageType.PasswordChangeRequest, .. Wired.Strings([], [])]);
        Assert.Equal("mock-new", (await scene.ReadAsync()).NewPassword);
        await scene.AcceptPartAsync(LoginScene.Interactive);
        await scene.ReadAsync();
        await scene.Host.SendAsync(LoginScene.Ask("", "", "Code"));
        if (end != "exception")
        {
            Assert.Equal(["mock-code"], await scene.ReadAnswersAsync());
        }

        await EndAsync();

        Assert.All(watch.Made, Zero);
        Assert.All(scene.Questions.Texts, each => Assert.All(each, one => Assert.Equal('\0', one)));
        Assert.Equal(end == "exception" ? 3 : 4, scene.Questions.Texts.Count);

        async Task EndAsync()
        {
            switch (end)
            {
                case "success":
                    var login = await scene.SucceedAsync();
                    // Only the connection's own keys and buffers stay.
                    var open = SecretWatch.Held(login.Link, []).Select(each => each.Array).ToList();
                    Assert.NotEmpty(open);
                    Assert.All(watch.Made.Where(each => !open.Contains(each)), Zero);
                    login.Dispose();
                    return;
                case "refusal":
                    await scene.RefuseAsync("none-left");
                    await scene.FailAsync(SshFailure.LoginRefused);
                    return;
                case "disconnect":
                    await scene.Host.SendAsync([
                        MessageType.Disconnect,
                        0,
                        0,
                        0,
                        2,
                        .. Wired.Strings([], []),
                    ]);
                    await scene.FailAsync(SshFailure.ConnectionLost);
                    return;
                case "lost":
                    scene.Host.HangUp();
                    break;
                case "timeout":
                    time.Advance(TestSettings.Bound);
                    await scene.FailAsync(SshFailure.TimedOut);
                    return;
                case "cancel":
                    await cancel.CancelAsync();
                    await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                        scene.Login.Bounded()
                    );
                    return;
                case "broken rule":
                    await scene.Host.SendAcceptAsync();
                    break;
            }
            await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
        }
    }

    /// <summary>The key was not let go of when the login ended.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_that_has_just_signed_is_cleared_when_the_login_ends(bool canceled)
    {
        using var folder = new TemporaryFolder();
        var (text, key) = PemFiles.Create("nistP256", "pkcs8 aes");
        KeyFiles.Write(folder.File("key"), text);
        using var cancel = new CancellationTokenSource();
        await using var scene = new LoginScene
        {
            Cancel = cancel.Token,
            Credentials = [new SshKeyFileCredential(folder.File("key"))],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Passphrases = [PemFiles.Passphrase],
            },
        };
        using var watch = scene.Watch();
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.ReadQueryAsync();
        await scene.AcceptKeyAsync("ecdsa-sha2-nistp256", key);
        await scene.ReadSignedAsync();

        if (canceled)
        {
            await cancel.CancelAsync();
        }
        else
        {
            scene.Host.HangUp();
        }
        var e = await Record.ExceptionAsync(() => scene.Login.Bounded());

        Assert.Equal(canceled, e is OperationCanceledException);
        Assert.Equal(canceled, e is not SshException);
        Assert.NotEmpty(watch.Made);
        Assert.All(watch.Made, Zero);
    }

    /// <summary>The connection stays, and its buffers with it.</summary>
    [Fact]
    public async Task A_password_is_in_no_buffer_once_the_host_has_answered()
    {
        SecretWatch? watch = null;
        var checkedBuffers = 0;
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Password = _ =>
                {
                    foreach (var made in watch!.Made)
                    {
                        checkedBuffers++;
                        Assert.Equal(-1, made.AsSpan().IndexOf("mock-password"u8));
                    }
                    return Questions.TypedAsync("mock-password");
                },
            },
        };
        watch = scene.Watch();
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.RefuseAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.SucceedAsync();

        Assert.True(checkedBuffers > 0);
        Assert.All(watch.Made, made => Assert.Equal(-1, made.AsSpan().IndexOf("mock-password"u8)));
        watch.Dispose();
    }

    /// <summary>Refused keys do not stay until the login has ended.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_key_is_cleared_at_once(bool hasSigned)
    {
        using var folder = new TemporaryFolder();
        KeyFiles.Write(folder.File("key"), PemFiles.Create("nistP256", "pkcs8").Text);
        SecretWatch? watch = null;
        var (before, left) = (0, 0);
        await using var scene = new LoginScene
        {
            Credentials =
            [
                new SshKeyFileCredential(folder.File("key")),
                new SshPasswordCredential(),
            ],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Password = _ =>
                {
                    // An ECDSA key has 32 bytes; the connection's own keys were made before it.
                    left = watch!
                        .Made.Skip(before)
                        .Count(each => each.AsSpan().ContainsAnyExcept((byte)0));
                    return Questions.TypedAsync("right");
                },
            },
        };
        watch = scene.Watch();
        await scene.StartAsync();
        before = watch.Made.Count;
        await scene.RefuseAsync(LoginScene.PublicKey, LoginScene.Password);
        var query = await scene.ReadQueryAsync();
        if (hasSigned)
        {
            await scene.AcceptKeyAsync(query);
            await scene.ReadSignedAsync();
        }
        Assert.Contains(watch.Made.Skip(before), each => each.AsSpan().ContainsAnyExcept((byte)0));
        await scene.RefuseAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.ReadAsync();
        await scene.SucceedAsync();

        Assert.Equal(0, left);
        watch.Dispose();
    }

    [Fact]
    public async Task No_line_of_the_log_and_no_exception_has_a_secret()
    {
        using var folder = new TemporaryFolder();
        KeyFiles.Write(folder.File("key"), PemFiles.Create("nistP256", "pkcs8 aes").Text);
        // Without the length of the type, what follows is read from the wrong place, up to the private number.
        string[] formats = ["openssh ed25519", "openssh ecdsa", "pkcs8 ed25519", "ppk ed25519"];
        var damaged = formats.Select(format => folder.File(format)).ToArray();
        foreach (var format in formats)
        {
            var (data, write) = DamagedKeyTests.Open(format);
            KeyFiles.Write(
                folder.File(format),
                write(
                    format.StartsWith("openssh", StringComparison.Ordinal)
                        ? [.. data[..8], .. data[12..]]
                        : data[1..]
                )
            );
        }
        await using var scene = new LoginScene
        {
            Credentials =
            [
                .. damaged.Select(path => new SshKeyFileCredential(path)),
                new SshKeyFileCredential(folder.File("key")),
                new SshPasswordCredential(),
                new SshInteractiveCredential(),
            ],
            Questions = new Questions
            {
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
                Passphrases = ["mock-secret-1", "mock-secret-2", "mock-secret-3"],
                Passwords = ["mock-secret-4"],
                Answer = _ => ["mock-secret-5", "mock-secret-6"],
            },
        };
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password, LoginScene.Interactive);
        await scene.ReadAsync();
        await scene.RefuseAsync(LoginScene.Interactive);
        await scene.ReadAsync();
        await scene.Host.SendAsync(LoginScene.Ask("", "", "Code"));

        var e = await scene.FailAsync(SshFailure.Other);

        Assert.DoesNotContain("mock-secret", e.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(scene.Log.Lines, line =>
            line.Contains("mock-secret", StringComparison.Ordinal)
        );
        Assert.Equal(
            damaged.Select(path => $"Skipped the key file {path}: Its data is damaged."),
            scene.Log.Warnings
        );
        Assert.Equal(6, scene.Questions.Texts.Count);
        Assert.All(scene.Questions.Texts, each => Assert.All(each, one => Assert.Equal('\0', one)));
    }

    private static void Zero(byte[] bytes) =>
        Assert.False(
            bytes.AsSpan().ContainsAnyExcept((byte)0),
            $"{bytes.Length} bytes hold something"
        );
}
