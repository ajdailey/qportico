using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Files by <c>ssh-keygen</c>, and the same files with one thing changed.</summary>
public sealed class OpenSshKeyTests : IDisposable
{
    private static readonly IReadOnlyList<JsonElement> _files = Vectors.Load("key_files");

    private readonly TemporaryFolder _folder = new();

    /// <summary>The files that take less than a second without optimization.</summary>
    public static TheoryData<int> Files =>
        new(Enumerable.Range(0, _files.Count).Where(index => Rounds(index) < 100));

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Files))]
    public async Task Each_file_is_read(int index)
    {
        var file = _files[index];
        using var text = await ReadAsync(file.Text("file"));
        var publicKey = PublicKeyFile.Parse(Encoding.UTF8.GetBytes(file.Text("publicKey")));

        var (open, locked) = KeyReader.Read(text);

        Assert.Equal(file.Text("cipher") == "none", open is not null);
        if (locked is not null)
        {
            // What the host is asked about, before any passphrase.
            Assert.Equal(publicKey.Blob, locked.PublicKey!.Blob);
        }
        using var key = open ?? KeyFiles.Unlock(locked!, file.Text("passphrase"));
        Assert.Equal(publicKey.Blob, key.PublicKey.Blob);
        Assert.True(KeyFiles.Signs(key, publicKey));
    }

    /// <summary>To unlock it takes most of a minute without optimization.</summary>
    [Fact]
    public async Task The_most_rounds_are_accepted()
    {
        var file = _files.Single(each =>
            each.GetProperty("rounds").GetInt32() == DerivationLimits.BcryptRounds
        );
        using var text = await ReadAsync(file.Text("file"));

        Assert.NotNull(KeyReader.Read(text).Locked);
    }

    [Theory]
    [InlineData("aes256-ctr")]
    [InlineData("aes256-cbc")]
    [InlineData("3des-cbc")]
    [InlineData("aes256-gcm@openssh.com")]
    [InlineData("chacha20-poly1305@openssh.com")]
    public async Task A_wrong_passphrase_is_named_and_leaves_nothing(string cipher)
    {
        var file = _files.First(each => each.Text("cipher") == cipher);
        using var text = await ReadAsync(file.Text("file"));
        var locked = KeyReader.Read(text).Locked!;

        using var watch = new SecretWatch();
        foreach (var wrong in (string[])["", "wrong", file.Text("passphrase") + " "])
        {
            Assert.Throws<WrongPassphraseException>(() => KeyFiles.Unlock(locked, wrong));
        }
        Assert.False(watch.HoldsAnything);

        // The same object still opens with the right one.
        KeyFiles.Unlock(locked, file.Text("passphrase")).Dispose();
        Assert.False(watch.HoldsAnything);
    }

    /// <summary>
    /// A cipher with a tag shows every change. Without the tag these two would open: one is the tag
    /// itself, the other the comment.
    /// </summary>
    [Theory]
    [InlineData("aes256-gcm@openssh.com", 1)]
    [InlineData("chacha20-poly1305@openssh.com", 1)]
    [InlineData("chacha20-poly1305@openssh.com", 28)]
    public async Task A_changed_byte_under_a_tag_is_noticed(string cipher, int fromEnd)
    {
        var file = _files.First(each => each.Text("cipher") == cipher);
        byte[] data;
        using (var text = await ReadAsync(file.Text("file")))
        using (var secret = text.Decode())
        {
            data = secret.Span.ToArray();
        }
        data[^fromEnd] ^= 1;
        using var changed = await ReadAsync(PemEncoding.WriteString(OpenSshKey.Label, data));
        var locked = KeyReader.Read(changed).Locked!;

        Assert.Throws<WrongPassphraseException>(() =>
            KeyFiles.Unlock(locked, file.Text("passphrase"))
        );
    }

    [Theory]
    [InlineData(0u, typeof(InvalidDataException))]
    [InlineData(1_025u, typeof(TooMuchWorkException))]
    [InlineData(0x7FFF_FFFFu, typeof(TooMuchWorkException))]
    [InlineData(0x8000_0000u, typeof(TooMuchWorkException))]
    [InlineData(uint.MaxValue, typeof(TooMuchWorkException))]
    public async Task Rounds_out_of_range_end_before_the_question(uint rounds, Type failure)
    {
        var e = await FailAsync(new Parts { Rounds = rounds });

        Assert.IsType(failure, e);
        if (rounds > 1_024)
        {
            Assert.Equal($"It asks for {rounds} bcrypt rounds, and the limit is 1024.", e.Message);
        }
    }

    [Theory]
    [InlineData(7)]
    [InlineData(65)]
    public async Task A_salt_out_of_range_is_damage(int length) =>
        Assert.IsType<InvalidDataException>(await FailAsync(new Parts { Salt = new byte[length] }));

    [Fact]
    public async Task What_no_passphrase_makes_usable_ends_before_the_question()
    {
        Assert.IsType<NotSupportedException>(await FailAsync(new Parts { Cipher = "aes256-xts" }));
        Assert.IsType<NotSupportedException>(await FailAsync(new Parts { Cipher = "none" }));
        Assert.IsType<NotSupportedException>(await FailAsync(new Parts { Derivation = "scrypt" }));
        Assert.IsType<NotSupportedException>(await FailAsync(new Parts { Keys = 2 }));
        Assert.IsType<NotSupportedException>(await FailAsync(new Parts { Keys = 0 }));
        Assert.IsType<InvalidDataException>(await FailAsync(new Parts { Data = [] }));
        Assert.IsType<InvalidDataException>(await FailAsync(new Parts { Data = new byte[31] }));
        Assert.IsType<InvalidDataException>(await FailAsync(new Parts { Behind = [0] }));
        Assert.IsType<InvalidDataException>(
            await FailAsync(new Parts { Magic = "openssh-key-v2" })
        );
        // The tag is missing.
        Assert.IsType<InvalidDataException>(
            await FailAsync(new Parts { Cipher = "aes256-gcm@openssh.com" })
        );
    }

    /// <summary>The changes to the data of a file without encryption, each alone.</summary>
    [Theory]
    [InlineData("numbers")]
    [InlineData("type")]
    [InlineData("public")]
    [InlineData("seed")]
    [InlineData("padding")]
    [InlineData("long padding")]
    public async Task Damaged_data_is_damage(string change)
    {
        Assert.IsType<InvalidDataException>(await FailAsync(Plain(change)));
        using var text = await ReadAsync(Write(Plain("nothing")));
        KeyReader.Read(text).Open!.Dispose();
    }

    /// <summary>
    /// The public key in the clear is what the host sees. Whoever can change the file could put another
    /// one there.
    /// </summary>
    [Fact]
    public async Task An_encrypted_file_with_another_public_key_is_damage()
    {
        var (parts, passphrase) = Encrypted();
        using var other = Ed25519PrivateKey.Create(new byte[32]);
        parts = parts with { Public = other.PublicKey.Blob };
        using var text = await ReadAsync(Write(parts));
        var locked = KeyReader.Read(text).Locked!;
        using var watch = new SecretWatch();

        Assert.Throws<InvalidDataException>(() => KeyFiles.Unlock(locked, passphrase));
        Assert.False(watch.HoldsAnything);
    }

    [Fact]
    public async Task A_cancel_before_the_work_ends_it()
    {
        var (parts, _) = Encrypted();
        using var text = await ReadAsync(Write(parts));
        using var passphrase = new Secret([1]);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            KeyReader
                .Read(text)
                .Locked!.Unlock(passphrase, null, new CancellationToken(canceled: true))
        );
    }

    private async Task<Exception> FailAsync(Parts parts)
    {
        using var text = await ReadAsync(Write(parts));
        using var watch = new SecretWatch();
        var e = Assert.ThrowsAny<Exception>(() => KeyReader.Read(text));
        Assert.False(watch.HoldsAnything);
        return e;
    }

    private Task<KeyText> ReadAsync(string text) => KeyFiles.ReadTextAsync(_folder, text);

    /// <summary>A file made here with <c>aes256-ctr</c>, one round and a passphrase.</summary>
    private static (Parts, string) Encrypted()
    {
        var parts = Plain("nothing");
        var salt = new byte[16];
        var data = parts.Data.Concat(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 }).ToArray();
        // Up to 16 bytes a block; the plain form has 8.
        var used = parts.Data.Length - parts.Padding;
        data = data[..(used + ((16 - (used % 16)) % 16))];
        for (var i = used; i < data.Length; i++)
        {
            data[i] = (byte)(i - used + 1);
        }
        using var material = BcryptPbkdf.Derive("mock"u8, salt, 1, 48, CancellationToken.None);
        // Counter mode is its own inverse.
        KeyFileCipher.Find("aes256-ctr").Decrypt(material.Span, data, default);
        return (
            new Parts
            {
                Public = parts.Public,
                Salt = salt,
                Data = data,
            },
            "mock"
        );
    }

    private static Parts Plain(string change)
    {
        var seed = RandomNumberGenerator.GetBytes(32);
        using var key = Ed25519PrivateKey.Create(seed);
        var point = key.PublicKey.Ed25519Point!;
        byte[] data =
        [
            .. Number(7),
            .. Number(change == "numbers" ? 8u : 7u),
            .. Wired.Strings(
                Encoding.ASCII.GetBytes(change == "type" ? "ssh-rsa" : "ssh-ed25519"),
                point,
                change == "seed" ? [.. seed, .. new byte[31]] : [.. seed, .. point],
                "mock comment"u8.ToArray()
            ),
        ];
        var padding = (8 - (data.Length % 8)) % 8;
        padding += change == "long padding" ? 8 : 0;
        data = [.. data, .. Enumerable.Range(1, padding).Select(each => (byte)each)];
        Assert.NotEqual(0, padding);
        data[^1] ^= (byte)(change == "padding" ? 1 : 0);
        using var other = Ed25519PrivateKey.Create(new byte[32]);
        return new Parts
        {
            Cipher = "none",
            Derivation = "none",
            Public = change == "public" ? other.PublicKey.Blob : key.PublicKey.Blob,
            Data = data,
            Padding = padding,
        };
    }

    private static string Write(Parts parts)
    {
        byte[] options =
            parts.Derivation == "none"
                ? []
                : [.. Wired.Strings(parts.Salt), .. Number(parts.Rounds)];
        return PemEncoding.WriteString(
            "OPENSSH PRIVATE KEY",
            [
                .. Encoding.ASCII.GetBytes(parts.Magic + "\0"),
                .. Wired.Strings(
                    Encoding.ASCII.GetBytes(parts.Cipher),
                    Encoding.ASCII.GetBytes(parts.Derivation),
                    options
                ),
                .. Number(parts.Keys),
                .. Wired.Strings(parts.Public.ToArray(), parts.Data),
                .. parts.Behind,
            ]
        );
    }

    private static byte[] Number(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private sealed record Parts
    {
        internal string Magic { get; init; } = "openssh-key-v1";
        internal string Cipher { get; init; } = "aes256-ctr";
        internal string Derivation { get; init; } = "bcrypt";
        internal byte[] Salt { get; init; } = new byte[16];
        internal uint Rounds { get; init; } = 1;
        internal uint Keys { get; init; } = 1;
        internal ReadOnlyMemory<byte> Public { get; init; } = MockPublic;
        internal byte[] Data { get; init; } = new byte[160];
        internal int Padding { get; init; }
        internal byte[] Behind { get; init; } = [];

        private static ReadOnlyMemory<byte> MockPublic
        {
            get
            {
                using var key = Ed25519PrivateKey.Create(new byte[32]);
                return key.PublicKey.Blob;
            }
        }
    }

    private static int Rounds(int index) => _files[index].GetProperty("rounds").GetInt32();
}
