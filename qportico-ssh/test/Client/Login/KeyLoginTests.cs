using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Logins with a key: when it signs, with what, and what is sent of it.</summary>
public sealed class KeyLoginTests
{
    private const string _ecdsa = "ecdsa-sha2-nistp256";
    private const string _sha512 = "rsa-sha2-512";
    private const string _sha256 = "rsa-sha2-256";
    private const string _sha1 = "ssh-rsa";

    [Fact]
    public async Task A_key_signs_only_after_the_host_has_named_it()
    {
        using var key = TestKey.Ecdsa();
        await using var scene = new LoginScene { Credentials = [new SshSignerCredential(key)] };
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(_ecdsa, query.Algorithm);
        Assert.Equal(key.Blob, query.Key);
        Assert.Empty(key.Requests);
        await scene.AcceptKeyAsync(query);
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();

        Assert.Equal([_ecdsa], key.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_host_that_names_another_key_or_algorithm_gets_no_signature(bool otherKey)
    {
        using var key = TestKey.Ecdsa();
        using var other = TestKey.Ecdsa();
        await using var scene = new LoginScene { Credentials = [new SshSignerCredential(key)] };
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.ReadQueryAsync();

        await (
            otherKey
                ? scene.AcceptKeyAsync(_ecdsa, other.Blob)
                : scene.AcceptKeyAsync("ecdsa-sha2-nistp384", key.Blob)
        );

        await scene.FailAsync(SshFailure.Other);
        Assert.Empty(key.Requests);
    }

    /// <summary>The refusal of the last one ends the login, so each list is complete.</summary>
    [Theory]
    [InlineData(null, false, _sha512, _sha256)]
    [InlineData(null, true, _sha512, _sha256, _sha1)]
    [InlineData("rsa-sha2-256,rsa-sha2-512,ssh-rsa", true, _sha512)]
    [InlineData("rsa-sha2-256,ssh-rsa", true, _sha256)]
    [InlineData("ssh-rsa,ssh-ed25519", true, _sha1)]
    [InlineData("ssh-rsa,ssh-ed25519", false)]
    [InlineData("ssh-ed25519", true)]
    [InlineData("", true)]
    public async Task An_RSA_key_is_offered_with_what_the_host_takes(
        string? named,
        bool allowWeak,
        params string[] expected
    )
    {
        using var key = TestKey.Rsa();
        await using var scene = new LoginScene
        {
            Credentials = [new SshSignerCredential(key)],
            SignatureAlgorithms = named,
            AllowWeak = allowWeak,
        };
        await scene.StartAsync(LoginScene.PublicKey);

        foreach (var algorithm in expected)
        {
            Assert.Equal(algorithm, (await scene.ReadQueryAsync()).Algorithm);
            await scene.RefuseAsync(LoginScene.PublicKey);
        }

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    /// <summary>A file says which key it has as often as it is asked, unless it hears that it is done.</summary>
    [Theory]
    [InlineData("ssh-ed25519", 0)]
    [InlineData("ssh-ed25519,rsa-sha2-512", 0)]
    [InlineData("", 0)]
    [InlineData("rsa-sha2-256,rsa-sha2-512", 1)] // OpenSSH 7.4, which takes the others too.
    [InlineData(null, 1)]
    public async Task A_file_whose_key_is_not_offered_is_done_with(string? named, int queries)
    {
        using var folder = new TemporaryFolder();
        KeyFiles.Write(folder.File("key"), PemFiles.Create("nistP256", "pkcs8").Text);
        var file = new SshKeyFileCredential(folder.File("key"));
        await using var scene = new LoginScene
        {
            Credentials = [file, file],
            SignatureAlgorithms = named,
        };
        await scene.StartAsync(LoginScene.PublicKey);
        for (var i = 0; i < queries; i++)
        {
            await scene.ReadQueryAsync();
            await scene.RefuseAsync(LoginScene.PublicKey);
        }

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData("ssh-rsa,ssh-dss", false, true)]
    [InlineData("ssh-ed25519", false, false)]
    [InlineData("rsa-sha2-512", false, false)]
    [InlineData(null, true, false)]
    public async Task A_refusal_that_SHA_1_could_help_says_so(
        string? named,
        bool allowWeak,
        bool expected
    )
    {
        using var key = TestKey.Rsa();
        await using var scene = new LoginScene
        {
            Credentials = [new SshSignerCredential(key)],
            SignatureAlgorithms = named,
            AllowWeak = allowWeak,
        };
        await scene.StartAsync(LoginScene.PublicKey);
        var queries = named switch
        {
            null => allowWeak ? 3 : 2,
            "rsa-sha2-512" => 1,
            _ => 0,
        };
        for (var i = 0; i < queries; i++)
        {
            await scene.ReadQueryAsync();
            await scene.RefuseAsync(LoginScene.PublicKey);
        }

        var mismatch = (await scene.FailAsync(SshFailure.LoginRefused)).Mismatch;

        Assert.Equal(expected, mismatch is not null);
        if (mismatch is not null)
        {
            Assert.Equal(
                (SshAlgorithmKind.LoginSignature, true),
                (mismatch.Kind, mismatch.WeakWouldHelp)
            );
            Assert.Equal(named?.Split(',') ?? [], mismatch.Offered);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_signature_over_SHA_1_is_reported_while_connected(bool file)
    {
        using var folder = new TemporaryFolder();
        using var key = TestKey.Rsa();
        KeyFiles.Write(folder.File("key"), PemFiles.Create("rsa", "pkcs8").Text);
        await using var scene = new LoginScene
        {
            Credentials =
            [
                file ? new SshKeyFileCredential(folder.File("key")) : new SshSignerCredential(key),
            ],
            SignatureAlgorithms = _sha1,
            AllowWeak = true,
        };
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        Assert.Equal(_sha1, (await scene.ReadSignedAsync(allowSha1: true)).Algorithm);

        var login = await scene.SucceedAsync();

        Assert.Equal(
            [new SshWeakness(SshAlgorithmKind.LoginSignature, _sha1)],
            login.Protection.Weak
        );
        Assert.Contains(scene.Log.Warnings, each => each.Contains(_sha1, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("throws")]
    [InlineData("cancels")]
    [InlineData("other key")]
    [InlineData("other algorithm")]
    [InlineData("other data")]
    [InlineData("garbage")]
    [InlineData("long")]
    public async Task A_signature_that_is_not_right_is_not_sent(string kind)
    {
        using var other = TestKey.Ecdsa();
        using var key = TestKey.Ecdsa();
        key.Answer = (algorithm, data, _) =>
            Task.FromResult(
                kind switch
                {
                    "null" => null,
                    "throws" => throw new InvalidOperationException("unplugged"),
                    "cancels" => throw new OperationCanceledException("taken out"),
                    "other key" => other.Sign(algorithm, data),
                    "other algorithm" => key.Sign("ecdsa-sha2-nistp384", data),
                    "other data" => key.Sign(algorithm, [.. data, 0]),
                    "garbage" => [1, 2, 3],
                    _ => new byte[1_000_000],
                }
            );
        await using var scene = new LoginScene
        {
            Credentials = [new SshSignerCredential(key), new SshPasswordCredential()],
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
        await scene.StartAsync(LoginScene.PublicKey, LoginScene.Password);
        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());

        Assert.Equal("right", (await scene.ReadAsync()).Password);
        await scene.SucceedAsync();

        Assert.Single(key.Requests);
    }

    /// <summary>The list the host sends later replaces the first one, up to three in all.</summary>
    [Fact]
    public async Task The_last_list_of_signatures_counts()
    {
        using var key = TestKey.Rsa();
        await using var scene = new LoginScene
        {
            Credentials = [new SshSignerCredential(key)],
            SignatureAlgorithms = _sha512,
        };
        await scene.StartAsync();
        await scene.Host.SendAsync(LoginScene.Extensions(_sha256));
        await scene.RefuseAsync(LoginScene.PublicKey);

        Assert.Equal(_sha256, (await scene.ReadQueryAsync()).Algorithm);
        await scene.Host.SendAsync(LoginScene.Extensions(_sha512));
        await scene.Host.SendAsync(LoginScene.Extensions(_sha512));

        await scene.FailAsync(SshFailure.Other);
    }

    /// <summary>
    /// A bit of the key flips in memory. The wrong signature could give the key away, and the next credential
    /// is tried.
    /// </summary>
    [Fact]
    public async Task A_key_that_signs_wrong_is_skipped()
    {
        using var folder = new TemporaryFolder();
        KeyFiles.Write(folder.File("key"), PemFiles.Create("ed25519", "pkcs8").Text);
        await using var scene = new LoginScene
        {
            Credentials =
            [
                new SshKeyFileCredential(folder.File("key")),
                new SshPasswordCredential(),
            ],
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
        using var watch = scene.Watch();
        await scene.StartAsync();
        var before = watch.Made.Count;
        await scene.RefuseAsync(LoginScene.PublicKey, LoginScene.Password);
        var query = await scene.ReadQueryAsync();
        var seed = Assert.Single(watch.Made.Skip(before), each =>
            each.Length == 32 && each.AsSpan().ContainsAnyExcept((byte)0)
        );
        seed[0] ^= 1;
        await scene.AcceptKeyAsync(query);

        Assert.Equal("right", (await scene.ReadAsync()).Password);

        Assert.Contains("The system made a wrong signature.", Assert.Single(scene.Log.Warnings));
        await scene.SucceedAsync();
    }

    /// <summary>The same file in two credentials, whose key the host does not take.</summary>
    [Fact]
    public async Task The_user_learns_once_that_others_can_read_a_key_file()
    {
        using var folder = new TemporaryFolder();
        File.WriteAllText(folder.File("key"), PemFiles.Create("nistP256", "pkcs8").Text);
        SharedFiles.LetOthersRead(folder.File("key"));
        var file = new SshKeyFileCredential(folder.File("key"));
        await using var scene = new LoginScene
        {
            Credentials = [file, file],
            Questions = new Questions { Trust = (_, _) => ValueTask.FromResult(SshTrust.Once) },
        };
        await scene.StartAsync(LoginScene.PublicKey);
        await scene.ReadQueryAsync();
        await scene.RefuseAsync(LoginScene.PublicKey);

        await scene.FailAsync(SshFailure.LoginRefused);

        Assert.Equal(2, scene.Log.Warnings.Count);
        Assert.Equal([file.Path], scene.Questions.Readable);
    }

    /// <summary>The host is asked with the key beside the file, and the file holds another one.</summary>
    [Fact]
    public async Task Nothing_is_signed_for_a_public_key_that_is_not_the_files()
    {
        using var folder = new TemporaryFolder();
        using var beside = TestKey.Ecdsa();
        var (text, inside) = PemFiles.Create("nistP256", "pkcs8 aes");
        KeyFiles.Write(folder.File("key"), text);
        File.WriteAllText(
            folder.File("key.pub"),
            $"{_ecdsa} {Convert.ToBase64String(beside.Blob)}\n"
        );
        await using var scene = new LoginScene
        {
            Credentials = [new SshKeyFileCredential(folder.File("key"))],
            Questions = new Questions
            {
                Passphrases = [PemFiles.Passphrase],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
        await scene.StartAsync(LoginScene.PublicKey);

        var query = await scene.ReadQueryAsync();
        Assert.Equal(beside.Blob, query.Key);
        await scene.AcceptKeyAsync(query);
        query = await scene.ReadQueryAsync();
        Assert.Equal(inside, query.Key);
        await scene.AcceptKeyAsync(query);
        Assert.Equal(inside, (await scene.ReadSignedAsync()).Key);
        await scene.SucceedAsync();

        Assert.Single(scene.Questions.Asked, "passphrase 1 key");
    }
}
