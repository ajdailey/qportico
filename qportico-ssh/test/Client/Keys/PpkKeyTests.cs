using System.Security.Cryptography;
using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// <c>.ppk</c> files written by <see cref="PpkFile"/>. Whether PuTTY writes them the same way is not
/// shown here.
/// </summary>
public sealed class PpkKeyTests : IDisposable
{
    private static readonly RSAParameters _rsa = NewRsa();
    private static readonly byte[] _seed = RandomNumberGenerator.GetBytes(32);

    private readonly TemporaryFolder _folder = new();

    public static TheoryData<string, int, bool> Files
    {
        get
        {
            var files = new TheoryData<string, int, bool>();
            foreach (var type in (string[])["ed25519", "nistp256", "nistp384", "nistp521", "rsa"])
            {
                foreach (var version in (int[])[2, 3])
                {
                    files.Add(type, version, false);
                    files.Add(type, version, true);
                }
            }
            return files;
        }
    }

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Each_version_is_read(string type, int version, bool isEncrypted)
    {
        var file = Create(type) with { Version = version };
        file = isEncrypted ? file : file with { Passphrase = null };
        using var text = await ReadAsync(file);

        var (open, locked) = KeyReader.Read(text);

        Assert.Equal(isEncrypted, locked is not null);
        if (locked is not null)
        {
            Assert.Equal(file.Public, locked.PublicKey!.Blob);
        }
        using var key = open ?? KeyFiles.Unlock(locked!, file.Passphrase!);
        Assert.Equal(file.Public, key.PublicKey.Blob);
        Assert.True(KeyFiles.Signs(key));
    }

    [Theory]
    [InlineData("Argon2d", 64, 2, 1)]
    [InlineData("Argon2i", 64, 2, 1)]
    [InlineData("Argon2id", 64, 1, 8)]
    [InlineData("Argon2id", 1_024, 3, 2)]
    public async Task Each_form_of_Argon2_is_read(string name, int memory, int passes, int threads)
    {
        var file = Create("ed25519") with
        {
            Derivation = name,
            Memory = memory,
            Passes = passes,
            Threads = threads,
        };
        using var text = await ReadAsync(file);

        KeyFiles.Unlock(KeyReader.Read(text).Locked!, file.Passphrase!).Dispose();
    }

    /// <summary>Without workers, with workers that help, and with workers that are closed.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Workers_help_with_a_file_of_several_lanes(bool hasWorkers, bool isClosed)
    {
        await using var workers = new TestWorkers(new TestLog());
        if (isClosed)
        {
            await workers.Workers.CloseAsync(TestSettings.Bound);
        }
        // Slices of 64 blocks: shorter ones ask for no help.
        var file = Create("ed25519") with { Memory = 1_024, Threads = 4 };
        using var text = await ReadAsync(file);
        using var passphrase = new Secret(Encoding.UTF8.GetBytes(file.Passphrase!));
        using var watched = new WatchedMemory();

        using var key = KeyReader
            .Read(text)
            .Locked!.Unlock(
                passphrase,
                hasWorkers ? workers.Workers : null,
                TestContext.Current.CancellationToken
            );

        Assert.Equal(file.Public, key.PublicKey.Blob);
        // The second buffer has a part for each thread.
        var threads = hasWorkers ? Math.Min(4, Environment.ProcessorCount) : 1;
        Assert.Equal(threads * Argon2Fill.WorkWords, watched.Lengths[1]);
        watched.AssertCleared(4);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public async Task Every_line_end_is_read(string lineEnd)
    {
        using var text = await ReadAsync(Create("rsa") with { LineEnd = lineEnd });

        KeyFiles.Unlock(KeyReader.Read(text).Locked!, "mock-p\u00E4ssphrase").Dispose();
    }

    [Fact]
    public async Task A_comment_outside_ASCII_is_part_of_the_MAC()
    {
        using var text = await ReadAsync(
            Create("ed25519") with
            {
                Passphrase = null,
                Comment = "mock \u20AC: comment",
            }
        );

        KeyReader.Read(text).Open!.Dispose();
    }

    /// <summary>The value has 32 bytes, also when it starts or ends with a zero.</summary>
    [Fact]
    public async Task An_Ed25519_number_of_another_length_is_damage()
    {
        byte[] seed = [0, .. _seed[1..31], 0];
        using var key = Ed25519PrivateKey.Create(seed);
        var file = new PpkFile
        {
            Type = "ssh-ed25519",
            Public = key.PublicKey.Blob.ToArray(),
            Private = Wired.Strings(seed),
        };

        using var whole = await ReadAsync(file);
        KeyFiles.Unlock(KeyReader.Read(whole).Locked!, file.Passphrase!).Dispose();
        foreach (var other in (byte[][])[seed[..31], seed[1..], [0, .. seed]])
        {
            using var text = await ReadAsync(file with { Private = Wired.Strings(other) });
            var locked = KeyReader.Read(text).Locked!;
            Assert.Throws<InvalidDataException>(() => KeyFiles.Unlock(locked, file.Passphrase!));
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_wrong_passphrase_is_named_and_leaves_nothing(int version)
    {
        using var text = await ReadAsync(Create("rsa") with { Version = version });
        var locked = KeyReader.Read(text).Locked!;
        using var watch = new SecretWatch();
        using var watched = new WatchedMemory();

        foreach (var wrong in (string[])["", "wrong"])
        {
            Assert.Throws<WrongPassphraseException>(() => KeyFiles.Unlock(locked, wrong));
        }

        Assert.NotEmpty(watch.Made);
        Assert.False(watch.HoldsAnything);
        // Argon2 makes four buffers each time.
        watched.AssertCleared(version == 3 ? 8 : 0);
    }

    /// <summary>The MAC covers each of these; without encryption the MAC has no secret.</summary>
    [Theory]
    [InlineData("Comment: mock", "Comment: Mock")]
    [InlineData("Private-MAC: ", "Private-MAC: 00")]
    [InlineData("Encryption: none", "Encryption: None")]
    public async Task A_changed_file_without_encryption_is_not_used(string old, string changed)
    {
        foreach (var version in (int[])[2, 3])
        {
            var file = Create("ed25519") with
            {
                Version = version,
                Passphrase = null,
                Change = text =>
                {
                    Assert.Contains(old, text, StringComparison.Ordinal);
                    text = text.Replace(old, changed, StringComparison.Ordinal);
                    // The MAC keeps its length.
                    return changed.EndsWith("00", StringComparison.Ordinal)
                        ? text[..^3] + "\n"
                        : text;
                },
            };
            using var text = await ReadAsync(file);

            var e = Assert.ThrowsAny<Exception>(() => KeyReader.Read(text));
            Assert.True(e is InvalidDataException or NotSupportedException, e.ToString());
        }
    }

    /// <summary>The MAC is right and the two halves are of different keys.</summary>
    [Theory]
    [MemberData(nameof(Files))]
    public async Task A_file_with_two_different_keys_is_refused(
        string type,
        int version,
        bool isEncrypted
    )
    {
        var file = Create(type) with { Version = version, Public = Other(type) };
        file = isEncrypted ? file : file with { Passphrase = null };
        using var text = await ReadAsync(file);
        using var watch = new SecretWatch();

        Assert.Throws<InvalidDataException>(() =>
        {
            var (open, locked) = KeyReader.Read(text);
            open?.Dispose();
            KeyFiles.Unlock(locked!, file.Passphrase!).Dispose();
        });

        Assert.False(watch.HoldsAnything);
    }

    public static TheoryData<long, long, long, bool> Work =>
        new()
        {
            { 262_145, 1, 1, true },
            { 9_999_999_999, 1, 1, true },
            { 262_144, 9, 1, true },
            { 64, 32_769, 1, true },
            { 8, 9_999_999_999, 1, true },
            { 1_024, 1, 65, true },
            { 0, 1, 1, false },
            { 64, 0, 1, false },
            { 64, 1, 0, false },
            { 15, 1, 2, false },
            { 10_000_000_000, 1, 1, false },
        };

    /// <summary>Checked while the file is read: no passphrase and no memory yet.</summary>
    [Theory]
    [MemberData(nameof(Work))]
    public async Task Work_out_of_range_ends_before_the_question(
        long memory,
        long passes,
        long threads,
        bool isTooMuch
    )
    {
        using var text = await ReadAsync(
            Create("ed25519") with
            {
                Memory = memory,
                Passes = passes,
                Threads = threads,
            }
        );

        var before = GC.GetAllocatedBytesForCurrentThread();
        var e = Record.Exception(() => KeyReader.Read(text));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1_024 * 1_024);
        Assert.IsType(isTooMuch ? typeof(TooMuchWorkException) : typeof(InvalidDataException), e);
    }

    [Fact]
    public async Task The_most_work_is_accepted()
    {
        using var most = await ReadAsync(Create("ed25519") with { Memory = 262_144, Passes = 8 });
        using var threads = await ReadAsync(Create("ed25519") with { Memory = 512, Threads = 64 });

        Assert.NotNull(KeyReader.Read(most).Locked);
        Assert.NotNull(KeyReader.Read(threads).Locked);
    }

    public static TheoryData<string, string, Type> Headers =>
        new()
        {
            { "File-3: ", "File-1: ", typeof(NotSupportedException) },
            { "File-3: ", "File-4: ", typeof(NotSupportedException) },
            { "File-3: ", "File-x: ", typeof(InvalidDataException) },
            { "aes256-cbc", "aes128-cbc", typeof(NotSupportedException) },
            { "Argon2id", "Argon2x", typeof(NotSupportedException) },
            { "Comment: ", "Remark: ", typeof(InvalidDataException) },
            { "ssh-ed25519", "ssh-rsa", typeof(InvalidDataException) },
            { "Public-Lines: 2", "Public-Lines: 1", typeof(InvalidDataException) },
            { "Private-Lines: 1", "Private-Lines: 9999999999", typeof(InvalidDataException) },
            { "Private-Lines: 1", "Private-Lines: 0", typeof(InvalidDataException) },
            { "Argon2-Salt: 01", "Argon2-Salt: 0", typeof(InvalidDataException) },
            { "Argon2-Memory: 64", "Argon2-Memory: +64", typeof(InvalidDataException) },
            { "Private-MAC: ", "Private-MAC: 0", typeof(InvalidDataException) },
            { "Private-MAC: ", "more: 1\nPrivate-MAC: ", typeof(InvalidDataException) },
        };

    [Theory]
    [MemberData(nameof(Headers))]
    public async Task A_damaged_header_ends_before_the_question(
        string old,
        string changed,
        Type failure
    )
    {
        using var text = await ReadAsync(
            Create("ed25519") with
            {
                Change = text =>
                {
                    Assert.Contains(old, text, StringComparison.Ordinal);
                    return text.Replace(old, changed, StringComparison.Ordinal);
                },
            }
        );

        Assert.IsType(failure, Record.Exception(() => KeyReader.Read(text)));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(65)]
    public async Task A_salt_out_of_range_is_damage(int length)
    {
        using var text = await ReadAsync(Create("ed25519") with { Salt = length });

        Assert.Throws<InvalidDataException>(() => KeyReader.Read(text));
    }

    /// <summary>A seed takes three blocks, which are one line of 64 characters.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(0)]
    public async Task Private_data_without_whole_blocks_ends_before_the_question(int left)
    {
        using var text = await ReadAsync(
            Create("ed25519") with
            {
                Change = text =>
                {
                    const string header = "Private-Lines: 1\n";
                    var start = text.IndexOf(header, StringComparison.Ordinal) + header.Length;
                    Assert.Equal('\n', text[start + 64]);
                    return text[..(start + left)] + text[(start + 64)..];
                },
            }
        );

        Assert.Throws<InvalidDataException>(() => KeyReader.Read(text));
    }

    [Fact]
    public async Task Text_behind_the_MAC_is_damage()
    {
        using var text = await ReadAsync(
            Create("ed25519") with
            {
                Change = text => text + "more\n",
            }
        );

        Assert.Throws<InvalidDataException>(() => KeyReader.Read(text));
    }

    internal static PpkFile Create(string type)
    {
        if (type == "rsa")
        {
            return new PpkFile
            {
                Type = "ssh-rsa",
                Public = KeyBlobs.Rsa(_rsa.Exponent!, _rsa.Modulus!),
                Private =
                [
                    .. Wired.Number(_rsa.D),
                    .. Wired.Number(_rsa.P),
                    .. Wired.Number(_rsa.Q),
                    .. Wired.Number(_rsa.InverseQ),
                ],
            };
        }
        using var key = Make(type, _seed);
        return new PpkFile
        {
            Type = key.PublicKey.Type,
            Public = key.PublicKey.Blob.ToArray(),
            Private = type == "ed25519" ? Wired.Strings(_seed) : Wired.Number(_seed),
        };
    }

    private static byte[] Other(string type)
    {
        if (type == "rsa")
        {
            return KeyBlobs.Rsa(_rsa.Exponent!, NewRsa().Modulus!);
        }
        using var key = Make(type, RandomNumberGenerator.GetBytes(31).Append((byte)1).ToArray());
        return key.PublicKey.Blob.ToArray();
    }

    private static PrivateKey Make(string type, byte[] number) =>
        type switch
        {
            "ed25519" => Ed25519PrivateKey.Create(number),
            "nistp256" => EcdsaPrivateKey.Create(NistCurve.P256, number),
            "nistp384" => EcdsaPrivateKey.Create(NistCurve.P384, number),
            _ => EcdsaPrivateKey.Create(NistCurve.P521, number),
        };

    private Task<KeyText> ReadAsync(PpkFile file) => KeyFiles.ReadTextAsync(_folder, file.Write());

    private static RSAParameters NewRsa()
    {
        using var rsa = RSA.Create(2_048);
        return rsa.ExportParameters(includePrivateParameters: true);
    }
}
