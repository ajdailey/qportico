using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Client.HostKeys;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>
/// The known plain key of a host has changed, and an authority for every host is known: the client connects once
/// more for a certificate, and trusts nothing else then.
/// </summary>
public sealed class ReplacedKeyTests : IDisposable
{
    private const string _plain = "ecdsa-sha2-nistp256";
    private const string _certified = "ecdsa-sha2-nistp256-cert-v01@openssh.com";

    private readonly TemporaryFolder _folder = new();
    private readonly TestKey _authority = TestKey.Ecdsa();
    private readonly TestKey _other = TestKey.Ecdsa();
    private readonly CancellationTokenSource _cancel = new();

    private string KnownHosts => _folder.File("known_hosts");

    public void Dispose()
    {
        _cancel.Dispose();
        _authority.Dispose();
        _other.Dispose();
        _folder.Dispose();
    }

    /// <summary>The two connections can lead to different hosts; the one that is certified counts.</summary>
    [Fact]
    public async Task A_valid_certificate_replaces_the_known_key()
    {
        var lines = Write();
        await using var scene = Scene(CreateHost(key => Certify(key, _authority)));
        await RefuseFirstAsync(scene);

        await scene.GoOnAsync();
        var login = await scene.SucceedAsync();

        Assert.Equal(2, scene.Dials);
        Assert.Empty(scene.Questions.Asked);
        Assert.Equal(
            PublicKey.FingerprintOf(scene.Host.OwnKey),
            login.Protection.HostKey.Fingerprint
        );
        var certificate = Assert.Single(scene.Questions.Replaced);
        Assert.Equal(PublicKey.FingerprintOf(_authority.Blob), certificate.AuthorityFingerprint);
        Assert.Equal(certificate, login.Protection.Certificate);
        Assert.Equal(lines, await File.ReadAllTextAsync(KnownHosts, CancellationToken.None));
    }

    /// <summary>The line that revokes the old key saves the first connection, and the message.</summary>
    [Fact]
    public async Task A_revoked_old_key_needs_no_second_connection()
    {
        Write($"@revoked * {MockKeys.P256.Line}\n");
        await using var scene = new LoginScene
        {
            Host = CreateHost(key => Certify(key, _authority)),
            Questions = new Questions(),
            KnownHosts = [KnownHosts],
        };

        await scene.StartAsync();
        var login = await scene.SucceedAsync();

        Assert.Equal(1, scene.Dials);
        Assert.NotNull(login.Protection.Certificate);
        Assert.Empty(scene.Questions.Replaced);
    }

    /// <summary>Whatever the second connection brings, the user learns about the key of the first.</summary>
    [Theory]
    [InlineData("no certificate", "has no valid certificate")]
    [InlineData("the known key", "has no valid certificate")]
    [InlineData("expired", "does not count: it is not valid now")]
    [InlineData("other name", "does not count: it is for \"lake\"")]
    [InlineData("condition", "does not count: it requires \"mock\"")]
    [InlineData("other authority", "does not count: its authority")]
    [InlineData("for users", "is not for hosts")]
    [InlineData("wrong signature", "signature")]
    [InlineData("revoked key", "has no valid certificate")]
    [InlineData("revoked authority", "is revoked. It signed")]
    [InlineData("damaged revocation", "has no valid certificate")]
    [InlineData("authority gone", "has no valid certificate")]
    [InlineData("file gone", "has no valid certificate")]
    [InlineData("hangs up", "closed the connection")]
    public async Task Without_a_valid_certificate_the_first_failure_stands(string what, string why)
    {
        var second = CreateHost(key =>
        {
            var mock = Certify(key, _authority);
            return what switch
            {
                "no certificate" or "the known key" => null,
                "expired" => mock with { Before = 1_000 },
                "other name" => mock with { Principals = ["lake"u8.ToArray()] },
                "condition" => mock with { Options = ["mock", ""] },
                "other authority" => Certify(key, _other),
                "for users" => mock with { Role = 1 },
                "wrong signature" => Certify(key, _other) with { AuthorityKey = _authority.Blob },
                _ => mock,
            };
        });
        Write(known: what == "the known key" ? second.OwnKey : null);
        await using var scene = Scene(second, number =>
        {
            if (number == 2)
            {
                ChangeFile();
            }
        });
        await RefuseFirstAsync(scene);

        if (what == "hangs up")
        {
            await second.ReadVersionAsync();
            second.HangUp();
        }
        else
        {
            await second.StartAsync();
            await second.ReplyAsync();
            // It learns nothing more.
            Assert.Empty(await second.ReadToEndAsync());
        }

        await ExpectFirstFailureAsync(scene);
        Assert.Equal(2, scene.Dials);
        Assert.Contains(scene.Log.Warnings, line => line.Contains(why, StringComparison.Ordinal));

        void ChangeFile()
        {
            if (what == "file gone")
            {
                File.Delete(KnownHosts);
                return;
            }
            if (what == "authority gone")
            {
                File.WriteAllText(KnownHosts, $"mock.example {MockKeys.P256.Line}\n");
                return;
            }
            File.AppendAllText(
                KnownHosts,
                what switch
                {
                    "revoked key" => $"@revoked * {PublicKey.Parse(second.OwnKey).Line}\n",
                    "revoked authority" => $"@revoked * {PublicKey.Parse(_authority.Blob).Line}\n",
                    "damaged revocation" => "@revoked * ssh-ed25519 AAAA\n",
                    _ => "",
                }
            );
        }
    }

    /// <summary>The question for another type of key must not turn a changed one into a choice.</summary>
    [Fact]
    public async Task A_key_that_would_be_asked_about_is_refused()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2_048);
        var second = new ScriptedHost { Rsa = rsa };
        second.Init = second.Init with { HostKeys = ["rsa-sha2-256"] };
        Write();
        await using var scene = Scene(second);
        await RefuseFirstAsync(scene);

        await second.StartAsync();
        await second.ReplyAsync();

        await ExpectFirstFailureAsync(scene);
    }

    /// <summary>No authority, or one whose certificate the host was already asked for.</summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("@cert-authority mock.example AUTHORITY\n", true)]
    [InlineData("@cert-authority [mock.example]:2222 AUTHORITY\n", false)]
    public async Task Nothing_to_gain_means_no_second_connection(string authority, bool isKnown)
    {
        await File.WriteAllTextAsync(
            KnownHosts,
            authority.Replace(
                "AUTHORITY",
                PublicKey.Parse(_authority.Blob).Line,
                StringComparison.Ordinal
            ) + $"mock.example {MockKeys.P256.Line}\n",
            CancellationToken.None
        );
        await using var scene = Scene(second: null);

        scene.Host.Init = scene.Host.Init with { HostKeys = [_plain] };
        scene.Begin();
        await scene.Host.StartAsync();
        await scene.Host.ReplyAsync();

        var e = await scene.FailAsync(SshFailure.HostKeyChanged);
        Assert.Equal(isKnown, e.HasAuthority);
        Assert.Equal(1, scene.Dials);
    }

    /// <summary>The certificate counts for the key alone. What fails later has its own reason.</summary>
    [Fact]
    public async Task A_refused_login_after_it_is_reported_as_one()
    {
        Write();
        await using var scene = Scene(CreateHost(key => Certify(key, _authority)));
        await RefuseFirstAsync(scene);

        await scene.GoOnAsync("password");

        await scene.FailAsync(SshFailure.LoginRefused);
        Assert.Equal(2, scene.Dials);
    }

    [Fact]
    public async Task A_cancel_between_the_connections_ends_the_attempt()
    {
        Write();
        await using var scene = Scene(
            CreateHost(key => Certify(key, _authority)),
            dialing: number =>
            {
                if (number == 2)
                {
                    _cancel.Cancel();
                }
            }
        );
        await RefuseFirstAsync(scene);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scene.Login.Bounded());
        Assert.Empty(scene.Questions.Replaced);
    }

    /// <summary>Six seconds of ten pass in the first connection, and four in the second one.</summary>
    [Fact]
    public async Task Both_connections_share_one_limit()
    {
        Write();
        var time = new ManualTime();
        var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var scene = Scene(
            CreateHost(key => Certify(key, _authority)),
            number =>
            {
                if (number == 2)
                {
                    again.SetResult();
                }
            },
            time,
            TimeSpan.FromSeconds(10)
        );
        scene.Begin();
        await scene.Host.StartAsync();
        time.Advance(TimeSpan.FromSeconds(6));
        await scene.Host.ReplyAsync();
        await again.Task.Bounded();
        Assert.False(scene.Login.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(4));

        await ExpectFirstFailureAsync(scene);
    }

    private async Task ExpectFirstFailureAsync(LoginScene scene)
    {
        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());
        Assert.True(e.Failure == SshFailure.HostKeyChanged, e.ToString());
        Assert.True(e.HasAuthority);
        Assert.Equal(_firstKey, e.HostKey!.Fingerprint);
        Assert.Empty(scene.Questions.Asked);
        Assert.Empty(scene.Questions.Replaced);
        Assert.Contains(scene.Log.Warnings, line =>
            line.StartsWith("No certificate vouches for the new key", StringComparison.Ordinal)
        );
    }

    private string _firstKey = "";

    /// <summary>Plays the first host, whose new key is refused. It learns nothing about the user.</summary>
    private async Task RefuseFirstAsync(LoginScene scene)
    {
        scene.Begin();
        await scene.Host.StartAsync();
        _firstKey = PublicKey.FingerprintOf(scene.Host.OwnKey);
        Assert.Equal(_plain, scene.Host.ClientInit.HostKeys[0]);
        await scene.Host.ReplyAsync();
        Assert.Empty(await scene.Host.ReadToEndAsync());
        scene.Continue();
    }

    private LoginScene Scene(
        ScriptedHost? second,
        Action<int>? dialing = null,
        TimeProvider? time = null,
        TimeSpan? timeout = null
    )
    {
        var first = new ScriptedHost();
        first.Init = first.Init with { HostKeys = [_certified, _plain] };
        _firstKey = PublicKey.FingerprintOf(first.OwnKey);
        return new LoginScene
        {
            Host = first,
            Second = second,
            Questions = new Questions(),
            KnownHosts = [KnownHosts],
            Dialing = dialing ?? (_ => { }),
            Time = time ?? TimeProvider.System,
            Timeout = timeout ?? TestSettings.Bound,
            Cancel = _cancel.Token,
        };
    }

    private static MockCertificate Certify(byte[] key, TestKey authority) =>
        new(key, authority) { Principals = ["mock.example"u8.ToArray()] };

    /// <summary>A host with a certificate, or with its plain key alone.</summary>
    private static ScriptedHost CreateHost(Func<byte[], MockCertificate?> certify)
    {
        var host = new ScriptedHost();
        host.ShownKey = certify(host.OwnKey)?.Build();
        host.Init = host.Init with
        {
            HostKeys = host.ShownKey is null ? [_plain] : [_plain, _certified],
        };
        return host;
    }

    /// <summary>Knows an authority for every host, and a key.</summary>
    private string Write(string more = "", byte[]? known = null)
    {
        var line = known is null ? MockKeys.P256.Line : PublicKey.Parse(known).Line;
        var lines =
            $"@cert-authority * {PublicKey.Parse(_authority.Blob).Line}\nmock.example {line}\n{more}";
        File.WriteAllText(KnownHosts, lines);
        return lines;
    }
}
