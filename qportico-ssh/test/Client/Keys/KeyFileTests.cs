using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Security;
using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;
using LoginKeyFile = QPortico.Ssh.Client.Keys.KeyFile;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>One key file in a login: what the host and the user are asked, in which order.</summary>
public sealed class KeyFileTests : IAsyncLifetime
{
    private const string _passphrase = PemFiles.Passphrase;

    private readonly TemporaryFolder _folder = new();
    private readonly TestLog _log = new();
    private readonly ManualTime _time = new();
    private readonly KeyRing _ring = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly TestWorkers _workers;
    private readonly LoginTimer _timer;

    public KeyFileTests()
    {
        _workers = new TestWorkers(_log);
        _timer = new LoginTimer(TimeSpan.FromSeconds(10), _time, _cancel.Token);
    }

    private string FilePath => _folder.File("mock.key");

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        // Deleted last, and also when a check fails here.
        using var folder = _folder;
        await _workers.DisposeAsync();
        _timer.Dispose();
        _cancel.Dispose();
        _ring.Dispose();
    }

    /// <summary>The first two rows of the design's table, and PuTTY's format.</summary>
    [Theory]
    [InlineData("openssh")]
    [InlineData("ppk")]
    public async Task A_public_key_in_the_file_is_offered_before_the_question(string format)
    {
        var (publicKey, passphrase) = WriteShown(format);
        var asked = Asks(passphrase);

        Assert.Null(await LogInAsync(asked, _ => false));
        Assert.Equal([$"offer {publicKey.Fingerprint}"], asked.Asked);

        asked.Asked.Clear();
        using var key = await LogInAsync(asked, _ => true);
        Assert.Equal(publicKey.Blob, key!.PublicKey.Blob);
        Assert.Equal([$"offer {publicKey.Fingerprint}", "passphrase 1 mock.key"], asked.Asked);
    }

    [Fact]
    public async Task A_key_without_a_passphrase_asks_nothing()
    {
        var (file, blob) = PemFiles.Create("nistP256", "pkcs8");
        KeyFiles.Write(FilePath, file);
        // The file shows its key, so nobody looks at this one.
        File.WriteAllText(FilePath + ".pub", "damaged");
        var asked = Asks();

        using var key = await LogInAsync(asked, _ => true);

        Assert.Equal(blob, key!.PublicKey.Blob);
        Assert.Equal([$"offer {key.PublicKey.Fingerprint}"], asked.Asked);
        Assert.Empty(_log.Lines);
    }

    [Theory]
    [InlineData("legacy AES-128-CBC")]
    [InlineData("pkcs8 aes")]
    public async Task With_a_public_key_file_the_host_is_asked_first(string format)
    {
        var publicKey = WriteWithPublic("nistP256", format);
        var asked = Asks(_passphrase);

        using var key = await LogInAsync(asked, _ => true);

        Assert.Equal(publicKey.Blob, key!.PublicKey.Blob);
        Assert.Equal([$"offer {publicKey.Fingerprint}", "passphrase 1 mock.key"], asked.Asked);
    }

    [Fact]
    public async Task A_refused_public_key_file_asks_nothing_and_says_how_to_repair_it()
    {
        var publicKey = WriteWithPublic("nistP256", "pkcs8 aes");
        var asked = Asks(_passphrase);

        Assert.Null(await LogInAsync(asked, _ => false));

        Assert.Equal([$"offer {publicKey.Fingerprint}"], asked.Asked);
        var line = Assert.Single(_log.Lines);
        Assert.Contains("mock.key: ", line);
        Assert.Contains("mock.key.pub", line);
        Assert.Contains("ssh-keygen -y", line);
    }

    /// <summary>
    /// The real key waits for its turn when another method comes first. It is cleared, and the file then starts
    /// with the key beside it and the question.
    /// </summary>
    [Fact]
    public async Task A_waiting_key_is_cleared_and_the_file_starts_anew()
    {
        var real = WriteWithPublic("nistP256", "pkcs8 aes");
        using var stale = Ed25519PrivateKey.Create(new byte[32]);
        File.WriteAllText(FilePath + ".pub", stale.PublicKey.Line);
        var asked = Asks(_passphrase, _passphrase);
        using var watch = new SecretWatch();
        var file = Open(asked);
        Assert.Equal(stale.PublicKey.Blob, (await file.OfferAsync().Bounded())!.Blob);
        Assert.False(file.Forget());
        Assert.Null(await file.UnlockAsync().Bounded());
        Assert.True(watch.HoldsAnything);

        Assert.True(file.Forget());

        Assert.False(watch.HoldsAnything);
        Assert.Equal(stale.PublicKey.Blob, (await file.OfferAsync().Bounded())!.Blob);
        Assert.Null(await file.UnlockAsync().Bounded());
        Assert.Equal(real.Blob, (await file.OfferAsync().Bounded())!.Blob);
        Assert.Equal(2, asked.Asked.Count);
    }

    /// <summary>
    /// The host takes the key beside the file, and another one is in the file. Nothing is signed for the
    /// first: the caller gets no private key for it.
    /// </summary>
    [Fact]
    public async Task Another_key_in_the_file_is_offered_as_a_new_key_without_a_question()
    {
        var real = WriteWithPublic("nistP256", "pkcs8 aes");
        using var stale = Ed25519PrivateKey.Create(new byte[32]);
        File.WriteAllText(FilePath + ".pub", stale.PublicKey.Line + " mock comment\n");
        var asked = Asks(_passphrase);
        var file = Open(asked);

        Assert.Equal(stale.PublicKey.Blob, (await file.OfferAsync().Bounded())!.Blob);
        Assert.Null(await file.UnlockAsync().Bounded());

        Assert.Equal(real.Blob, (await file.OfferAsync().Bounded())!.Blob);
        using var key = await file.UnlockAsync().Bounded();
        Assert.Equal(real.Blob, key!.PublicKey.Blob);
        Assert.Null(await file.OfferAsync().Bounded());
        Assert.Single(asked.Asked);
        Assert.Contains("ssh-keygen -y", Assert.Single(_log.Warnings));
    }

    /// <summary>The last row: without a public key the user comes first.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("damaged")]
    [InlineData("ssh-ed25519 AAAA")]
    [InlineData("two lines")]
    [InlineData("certificate")]
    [InlineData("too long")]
    [InlineData("other type")]
    public async Task Without_a_usable_public_key_file_the_user_is_asked_first(string? beside)
    {
        var real = WriteWithPublic("nistP256", "legacy AES-128-CBC");
        using var other = Ed25519PrivateKey.Create(new byte[32]);
        var content = beside switch
        {
            "two lines" => $"{real.Line} mock\n{real.Line} mock\n",
            "certificate" => "ssh-ed25519-cert-v01@openssh.com "
                + Convert.ToBase64String(
                    Wired.Strings(
                        Encoding.ASCII.GetBytes("ssh-ed25519-cert-v01@openssh.com"),
                        new byte[32]
                    )
                ),
            "too long" => real.Line.PadRight(PublicKeyFile.Longest + 1),
            // An "EC PRIVATE KEY" cannot hold it.
            "other type" => other.PublicKey.Line,
            _ => beside,
        };
        if (content is null)
        {
            File.Delete(FilePath + ".pub");
        }
        else
        {
            File.WriteAllText(FilePath + ".pub", content);
        }
        var asked = Asks(_passphrase);

        using var key = await LogInAsync(asked, _ => true);

        Assert.Equal(real.Blob, key!.PublicKey.Blob);
        Assert.Equal(["passphrase 1 mock.key", $"offer {real.Fingerprint}"], asked.Asked);
        if (beside is null)
        {
            Assert.Empty(_log.Lines);
        }
        else
        {
            Assert.StartsWith("Not used: ", Assert.Single(_log.Lines));
        }
    }

    [Fact]
    public async Task Three_wrong_passphrases_are_the_end()
    {
        var (publicKey, _) = WriteShown("openssh");
        var asked = Asks("wrong 1", "", "wrong 3", "wrong 4");

        Assert.Null(await LogInAsync(asked, _ => true));

        Assert.Equal(
            [
                $"offer {publicKey.Fingerprint}",
                "passphrase 1 mock.key",
                "passphrase 2 mock.key",
                "passphrase 3 mock.key",
            ],
            asked.Asked
        );
        Assert.All(_log.Lines, line => Assert.DoesNotContain("wrong 1", line));
        Assert.All(asked.Given, given =>
            Assert.Throws<ObjectDisposedException>(() => given.Span.Length)
        );
    }

    /// <summary>A slow computer would otherwise use up the host's time.</summary>
    [Fact]
    public async Task Unlocking_does_not_use_up_the_time_for_the_login()
    {
        var (_, passphrase) = WriteShown("ppk");
        using var working = new WatchedMemory { Made = _ => _time.Advance(TimeSpan.FromHours(1)) };

        using var key = await LogInAsync(Asks(passphrase), _ => true);

        Assert.NotNull(key);
        Assert.NotEqual(0, working.Count);
        Assert.False(_timer.Expired);
    }

    [Fact]
    public async Task No_passphrase_ends_the_file()
    {
        var (publicKey, _) = WriteShown("openssh");
        var asked = Asks();

        Assert.Null(await LogInAsync(asked, _ => true));

        Assert.Equal([$"offer {publicKey.Fingerprint}", "passphrase 1 mock.key"], asked.Asked);
        Assert.Empty(_log.Lines);
    }

    [Theory]
    [InlineData("missing", "does not exist")]
    [InlineData("damaged", "damaged")]
    [InlineData("too much work", "and the limit is 1024")]
    public async Task A_file_that_cannot_be_used_is_skipped_without_a_question(
        string state,
        string reason
    )
    {
        var file = Vectors.Load("key_files").First(each => each.Text("cipher") == "aes256-ctr");
        var text = file.Text("file");
        if (state != "missing")
        {
            text = state == "damaged" ? text[..200] : WithRounds(text, 9_999);
            KeyFiles.Write(FilePath, text);
        }
        var asked = Asks("m");

        Assert.Null(await LogInAsync(asked, _ => true));

        Assert.Empty(asked.Asked);
        var line = Assert.Single(_log.Lines);
        Assert.Contains(reason, line);
        // Not found is usual; the rest is worth a warning.
        Assert.Equal(state == "missing", _log.Warnings.IsEmpty);
    }

    /// <summary>A path from the settings cannot start a line of its own in the log.</summary>
    [Fact]
    public async Task A_path_is_cleaned_for_the_log()
    {
        var file = Open(Asks(), _folder.File("a\nINFO forged \u202E"));

        Assert.Null(await file.OfferAsync().Bounded());

        var line = Assert.Single(_log.Lines);
        Assert.DoesNotContain('\n', line);
        Assert.DoesNotContain('\u202E', line);
    }

    /// <summary>The time depends on the user and the file, not on the host.</summary>
    [Fact]
    public async Task The_login_timer_stands_still_during_the_question()
    {
        WriteShown("openssh");
#pragma warning disable CA2000 // The class under test clears it.
        var asked = new Questions
        {
            Passphrase = _ =>
            {
                _time.Advance(TimeSpan.FromHours(1));
                return Task.FromResult<SecretText?>(new SecretText("mock-passphrase"));
            },
        };
#pragma warning restore CA2000

        using var key = await LogInAsync(asked, _ => true);

        Assert.NotNull(key);
        Assert.False(_timer.Expired);
    }

    /// <summary>The user answers after the login has ended: the passphrase is cleared all the same.</summary>
    [Fact]
    public async Task A_cancel_during_the_question_ends_the_login_and_clears_a_late_answer()
    {
        WriteShown("openssh");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<SecretText?>();
        var file = Open(
            new Questions
            {
                Passphrase = _ =>
                {
                    started.SetResult();
                    return answer.Task;
                },
            }
        );
        await file.OfferAsync().Bounded();
        var unlock = file.UnlockAsync();
        await started.Task.Bounded();

        await _cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => unlock.Bounded());

#pragma warning disable CA2000 // The class under test clears it.
        var late = new SecretText("mock-passphrase");
#pragma warning restore CA2000
        // Continuations run within this call.
        answer.SetResult(late);
        Assert.Throws<ObjectDisposedException>(() => late.Span.Length);
    }

    /// <summary>Whatever a login does with a file, the ring ends with every key cleared.</summary>
    [Theory]
    [InlineData("used")]
    [InlineData("refused")]
    [InlineData("another key")]
    [InlineData("not used")]
    public async Task Every_key_is_zero_after_the_login(string end)
    {
        WriteWithPublic("nistP256", "pkcs8 aes");
        if (end == "another key")
        {
            using var stale = Ed25519PrivateKey.Create(new byte[32]);
            File.WriteAllText(FilePath + ".pub", stale.PublicKey.Line);
        }
        else
        {
            File.Delete(FilePath + ".pub");
        }
        var file = Open(Asks(_passphrase));
        await file.OfferAsync().Bounded();
        PrivateKey? key = null;
        if (end == "another key")
        {
            Assert.Null(await file.UnlockAsync().Bounded());
        }
        var held = SecretWatch.Held(file, []).Select(secret => secret.Array).Distinct().ToList();
        Assert.Contains(held, bytes => bytes.Any(each => each != 0));
        if (end == "used")
        {
            key = await file.UnlockAsync().Bounded();
            Assert.True(KeyFiles.Signs(key!));
        }
        else if (end == "refused")
        {
            file.Refused();
            // At once, not at the end of the login.
            Assert.All(held, bytes => Assert.All(bytes, each => Assert.Equal(0, each)));
        }

        _ring.Dispose();

        Assert.All(held, bytes => Assert.All(bytes, each => Assert.Equal(0, each)));
    }

    /// <summary>A login: offers each key to a host and returns the one it takes.</summary>
    private async Task<PrivateKey?> LogInAsync(Questions asked, Func<PublicKey, bool> takes)
    {
        var file = Open(asked);
        while (await file.OfferAsync().Bounded() is { } offered)
        {
            asked.Asked.Enqueue($"offer {offered.Fingerprint}");
            if (!takes(offered))
            {
                file.Refused();
            }
            else if (await file.UnlockAsync().Bounded() is { } key)
            {
                return key;
            }
        }
        return null;
    }

    private LoginKeyFile Open(Questions asked, string? path = null) =>
        new(path ?? FilePath, asked, _timer, _workers.Workers, _ring, _log, OsTraits.Current);

    private static Questions Asks(params string?[] passphrases) =>
        new() { Passphrases = passphrases };

    /// <summary>Writes an encrypted file that shows its public key.</summary>
    private (PublicKey PublicKey, string Passphrase) WriteShown(string format)
    {
        if (format == "ppk")
        {
            var ppk = PpkKeyTests.Create("nistp256");
            KeyFiles.Write(FilePath, ppk.Write());
            return (PublicKey.Parse(ppk.Public), ppk.Passphrase!);
        }
        var file = Vectors.Load("key_files").Single(each => each.Text("cipher") == "aes128-ctr");
        KeyFiles.Write(FilePath, file.Text("file"));
        return (
            PublicKeyFile.Parse(Encoding.UTF8.GetBytes(file.Text("publicKey"))),
            file.Text("passphrase")
        );
    }

    /// <summary>Writes an encrypted PEM file and the right public key beside it.</summary>
    private PublicKey WriteWithPublic(string type, string format)
    {
        var (file, blob) = PemFiles.Create(type, format);
        KeyFiles.Write(FilePath, file);
        var publicKey = PublicKey.Parse(blob);
        File.WriteAllText(FilePath + ".pub", publicKey.Line + " mock comment\n");
        return publicKey;
    }

    private static string WithRounds(string text, int rounds)
    {
        var fields = PemEncoding.Find(text);
        var data = Convert.FromBase64String(text[fields.Base64Data]);
        // The options: a string with a salt of 16 bytes and the rounds.
        var at = data.AsSpan().IndexOf("bcrypt"u8) + 6 + 4 + 4 + 16;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(at), rounds);
        return PemEncoding.WriteString(text[fields.Label], data);
    }
}
