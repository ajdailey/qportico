using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Keys;

public sealed class PemKeyTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public static TheoryData<string, string> Keys
    {
        get
        {
            var keys = new TheoryData<string, string>
            {
                { "ed25519", "pkcs8" },
                { "ed25519", "pkcs8 pkcs12" },
            };
            foreach (var type in (string[])["rsa", "nistP256", "nistP384", "nistP521"])
            {
                foreach (var format in PemFiles.Formats)
                {
                    keys.Add(type, format);
                }
            }
            return keys;
        }
    }

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Keys))]
    public async Task Each_format_is_read(string type, string format)
    {
        var (file, publicKey) = PemFiles.Create(type, format);
        using var text = await ReadAsync(file);

        Assert.Equal(PemFiles.IsEncrypted(format), IsEncrypted(text));
        using var key = Read(text);

        Assert.Equal(publicKey, key.PublicKey.Blob);
        Assert.True(KeyFiles.Signs(key));
    }

    /// <summary>Blocks before the key, Windows line ends and text around it.</summary>
    [Theory]
    [InlineData("legacy")]
    [InlineData("legacy AES-128-CBC")]
    [InlineData("pkcs8 aes")]
    public async Task What_surrounds_the_key_does_not_matter(string format)
    {
        var (file, publicKey) = PemFiles.Create("nistP256", format);
        var before = "Bag Attributes\n" + PemEncoding.WriteString("EC PARAMETERS", [1, 2, 3]);
        using var text = await ReadAsync(
            $"{before}\n{file.TrimEnd()}\nafter\n".ReplaceLineEndings("\r\n")
        );

        using var key = Read(text);

        Assert.Equal(publicKey, key.PublicKey.Blob);
        Assert.True(KeyFiles.Signs(key));
    }

    /// <summary>
    /// About one wrong passphrase in 256 decrypts to data with valid padding, which must not count
    /// as a damaged file.
    /// </summary>
    [Theory]
    [InlineData("rsa", "legacy AES-128-CBC")]
    [InlineData("nistP256", "legacy AES-128-CBC")]
    [InlineData("nistP256", "pkcs8 aes")]
    [InlineData("nistP256", "pkcs8 pkcs12")]
    public async Task Any_wrong_passphrase_is_reported_as_one(string type, string format)
    {
        using var text = await ReadAsync(PemFiles.Create(type, format).Text);

        for (var i = 0; i < 2000; i++)
        {
            Assert.Throws<WrongPassphraseException>(() => KeyFiles.Read(text, $"wrong {i}"));
        }
        Assert.Throws<WrongPassphraseException>(() => KeyFiles.Read(text, ""));
    }

    [Theory]
    [InlineData("DSA PRIVATE KEY", "3003020100")]
    [InlineData("ANY PRIVATE KEY", "3003020100")]
    // The key types DSA and X25519.
    [InlineData("PRIVATE KEY", "3010020100300906072A8648CE3804010400")]
    [InlineData("PRIVATE KEY", "300C020100300506032B656E0400")]
    public async Task An_unknown_type_is_reported(string label, string data)
    {
        using var text = await ReadAsync(
            PemEncoding.WriteString(label, Convert.FromHexString(data))
        );

        Assert.Throws<NotSupportedException>(() => KeyReader.Read(text));
    }

    [Theory]
    [InlineData("DEK-Info: MOCK-CBC,00")]
    [InlineData("DEK-Info: AES-128-CBC")]
    [InlineData("Other: 1")]
    public async Task Unknown_encryption_is_reported_before_a_question(string line)
    {
        using var text = await ReadAsync(
            $"-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\n{line}\n\nAAAA\n"
                + "-----END RSA PRIVATE KEY-----\n"
        );

        Assert.Throws<NotSupportedException>(() => KeyReader.Read(text));
    }

    /// <summary>A shortened or changed file never fails in a way the caller does not expect.</summary>
    [Theory]
    [MemberData(nameof(Keys))]
    public async Task A_damaged_file_is_reported(string type, string format)
    {
        var file = PemFiles.Create(type, format).Text;
        for (var i = 0; i < file.Length; i += KeyFiles.Step(type, 1 + (file.Length / 60)))
        {
            foreach (
                var damaged in (string[])
                    [file[..i], file[..i] + "A" + file[(i + 1)..], file.Remove(i, 1)]
            )
            {
                try
                {
                    using var text = await ReadAsync(damaged);
                    Read(text).Dispose();
                }
                catch (Exception e)
                    when (e
                            is InvalidDataException
                                or NotSupportedException
                                or WrongPassphraseException
                    )
                {
                    // Reported.
                }
            }
        }
    }

    /// <summary>The public point is not on the curve, so the data cannot be a key.</summary>
    [Theory]
    [InlineData("sec1", "EC PRIVATE KEY")]
    [InlineData("pkcs8", "PRIVATE KEY")]
    [InlineData("pkcs8", "ENCRYPTED PRIVATE KEY")]
    public async Task A_point_outside_the_curve_is_reported_as_damage(string format, string label)
    {
        using var source = await KeyFiles.ReadTextAsync(
            KeyFiles.Data("explicit", "nistP256." + format)
        );
        using var secret = source.Decode();
        var data = secret.Array;
        data[^1] ^= 1; // The point is at the end.
        using var text = await ReadAsync(
            PemEncoding.WriteString(
                label,
                label.StartsWith("ENCRYPTED", StringComparison.Ordinal)
                    ? PemFiles.Encrypt(data)
                    : data
            )
        );

        var e = Assert.Throws<InvalidDataException>(() => Read(text));

        Assert.Equal("Its data is damaged.", e.Message);
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused()
    {
        var key = PemFiles.Create("nistP256", "pkcs8").Text;
        using (await ReadAsync(key.PadRight(KeyText.LargestFile)))
        {
            // At the limit.
        }

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReadAsync(key.PadRight(KeyText.LargestFile + 1))
        );
    }

    [Fact]
    public async Task Disposing_clears_the_text()
    {
        var text = await ReadAsync(PemFiles.Create("nistP256", "pkcs8").Text);
        var block = text.Block;

        text.Dispose();

        Assert.True(block.Length > 0 && block.Span.TrimStart('\0').IsEmpty);
    }

    private static bool IsEncrypted(KeyText text)
    {
        var (open, locked) = KeyReader.Read(text);
        open?.Dispose();
        return locked is not null;
    }

    private static PrivateKey Read(KeyText text) => KeyFiles.Read(text, PemFiles.Passphrase);

    private Task<KeyText> ReadAsync(string text) => KeyFiles.ReadTextAsync(_folder, text);
}
