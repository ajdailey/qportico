using System.Formats.Asn1;
using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Keys;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>
/// What a damaged private key tells: the log has the text of every failure, and a parser that reads from the
/// wrong place takes bytes of the private key for a length, a number or a name.
/// </summary>
public sealed class DamagedKeyTests : IDisposable
{
    /// <summary>Every text a damaged private part may give. None has a part of the data.</summary>
    private static readonly string[] _texts =
    [
        "The passphrase is wrong.",
        "Its data is damaged.",
        "Its data is damaged or not supported.",
        "Its key type is not supported.",
        "Its RSA key is too short; the least is 2048 bits.",
        "Its RSA key has more than two factors.",
        "Its private number is not one of its curve.",
        "Its elliptic curve is not a NIST curve of SSH.",
        "Its public key belongs to another private key. The file is damaged or was altered.",
        "The numbers of an RSA key do not fit together.",
        "This system does not take an RSA key of this size. Keys of 2048, 3072 and 4096 bits work everywhere.",
    ];

    private readonly TemporaryFolder _folder = new();

    public static TheoryData<string> Formats =>
        [
            "openssh ed25519",
            "openssh ecdsa",
            "openssh rsa",
            "pkcs8 ed25519",
            "pkcs8 nistP256",
            "pkcs8 rsa",
            "pkcs8 pkcs12 ed25519",
            "pkcs8 pkcs12 nistP256",
            "legacy nistP256",
            "legacy rsa",
            "ppk ed25519",
            "ppk nistp256",
            "ppk rsa",
        ];

    public void Dispose() => _folder.Dispose();

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task No_failure_tells_what_the_private_part_holds(string format)
    {
        var (data, write) = Open(format);
        var failures = 0;
        // Every place in a short key, and at least 75 in one of RSA.
        for (var at = 0; at < data.Length; at += KeyFiles.Step(format, 1 + (data.Length / 150)))
        {
            byte[][] changes =
            [
                [.. data[..at], 0, .. data[(at + 1)..]],
                [.. data[..at], 0x7F, .. data[(at + 1)..]],
                [.. data[..at], (byte)(data[at] ^ 1), .. data[(at + 1)..]],
                [.. data[..at], .. data[(at + 1)..]],
                [.. data[..at], data[at], .. data[at..]],
                data[..at],
            ];
            foreach (var change in changes)
            {
                using var text = await KeyFiles.ReadTextAsync(_folder, write(change));
                PrivateKey? key = null;
                var e = Record.Exception(() => key = KeyFiles.Read(text, PemFiles.Passphrase));
                key?.Dispose();
                if (e is not null)
                {
                    failures++;
                    Assert.True(_texts.Contains(e.Message), $"At {at}: {e}");
                    Assert.True(
                        e.InnerException is null || e.Message == _texts[^1],
                        $"At {at}: {e}"
                    );
                }
            }
        }
        Assert.True(failures > 20);
    }

    /// <summary>A second public key beside the private one: whoever reads that one trusts another key.</summary>
    [Theory]
    [InlineData("ed25519")]
    [InlineData("nistP256")]
    [InlineData("rsa")]
    public async Task The_public_key_in_PKCS_8_has_to_fit(string type)
    {
        var (plain, _) = Open("pkcs8 " + type);
        using var key = await ReadAsync(plain);
        using var other = await ReadAsync(Open("pkcs8 " + type).Data);

        using (var same = await ReadAsync(WithPublic(plain, key.PublicKey)))
        {
            Assert.Equal(key.PublicKey.Blob, same.PublicKey.Blob);
        }
        // In an RSA key the last byte is the exponent's.
        var near = Encode(key.PublicKey).ToArray();
        near[^1] ^= 2;
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(WithPublic(plain, near)));
        // The curve's key is a fixed one here.
        var shown = type == "nistP256" ? OtherPoint() : Encode(other.PublicKey);
        var e = await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReadAsync(WithPublic(plain, shown))
        );
        Assert.Equal("Its data is damaged.", e.Message);
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAsync(WithPublic(plain, [])));
        // The same through the encryption.
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString(
                "ENCRYPTED PRIVATE KEY",
                PemFiles.Encrypt(WithPublic(plain, shown))
            )
        );
        Assert.Throws<InvalidDataException>(() => KeyFiles.Read(text, PemFiles.Passphrase));
    }

    /// <summary>A bit that flips in memory: one wrong signature can give the private key away.</summary>
    [Theory]
    [InlineData("ed25519", "ssh-ed25519")]
    [InlineData("nistP256", "ecdsa-sha2-nistp256")]
    [InlineData("rsa", "ssh-rsa")]
    public async Task A_wrong_signature_is_not_handed_out(string type, string algorithm)
    {
        using var key = await ReadAsync(Open("pkcs8 " + type).Data);
        key.Sign(algorithm, "mock data"u8);
        foreach (var secret in Crypto.SecretWatch.Held(key, []).ToList())
        {
            secret.Span[^3] ^= 4;
        }

        if (key is RsaPrivateKey rsa)
        {
            // The system holds the right numbers; this way takes the changed ones each time.
            var e = Assert.Throws<CryptographicException>(() =>
                rsa.SignSha1WithLibrary("mock data"u8)
            );
            Assert.Null(e.InnerException);
        }
        else if (type == "ed25519")
        {
            Assert.Throws<CryptographicException>(() => key.Sign(algorithm, "mock data"u8));
        }
        else
        {
            // The system holds the right number, so it signs right.
            Assert.True(KeyFiles.Signs(key));
        }
    }

    [Fact]
    public void Each_signature_is_verified()
    {
        using var other = Ed25519PrivateKey.Create(new byte[32]);
        using var key = new WrongKey(other.PublicKey);

        Assert.Throws<CryptographicException>(() => key.Sign("ssh-ed25519", "mock data"u8));
    }

    /// <summary>Returns the private part of a file as it is in the clear, and a way to put it in a file.</summary>
    internal static (byte[] Data, Func<byte[], string> Write) Open(string format)
    {
        var parts = format.Split(' ');
        var type = parts[^1];
        switch (parts[0])
        {
            case "openssh":
                var index = type switch
                {
                    "ed25519" => 0,
                    "ecdsa" => 1,
                    _ => 2,
                };
                return OpenOpenSsh(Vectors.Load("key_files")[index].Text("file"));
            case "ppk":
                var file = PpkKeyTests.Create(type) with { Passphrase = null };
                // The file has a MAC over the changed data, so the reader comes to the numbers.
                return (file.Private, data => (file with { Private = data }).Write());
            case "pkcs8" when parts.Length == 3:
                return (Decode(PemFiles.Create(type, "pkcs8").Text).Data, data =>
                    PemEncoding.WriteString("ENCRYPTED PRIVATE KEY", PemFiles.Encrypt(data))
                );
            default:
                return Decode(PemFiles.Create(type, parts[0]).Text);
        }
    }

    /// <summary>The private part is the last string of the file, and has its length in front.</summary>
    private static (byte[] Data, Func<byte[], string> Write) OpenOpenSsh(string text)
    {
        var (whole, write) = Decode(text);
        var reader = new WireReader(whole.AsSpan("openssh-key-v1\0".Length));
        for (var i = 0; i < 3; i++)
        {
            reader.ReadString();
        }
        reader.ReadUInt32();
        reader.ReadString();
        var data = reader.ReadString().ToArray();
        var front = whole[..^(4 + data.Length)];
        return (data, changed => write([.. front, .. Wired.Strings(changed)]));
    }

    private static (byte[] Data, Func<byte[], string> Write) Decode(string text)
    {
        var fields = PemEncoding.Find(text);
        return (Convert.FromBase64String(text[fields.Base64Data]), data =>
            PemEncoding.WriteString(text[fields.Label], data)
        );
    }

    private async Task<PrivateKey> ReadAsync(byte[] data)
    {
        using var text = await KeyFiles.ReadTextAsync(
            _folder,
            PemEncoding.WriteString("PRIVATE KEY", data)
        );
        return KeyReader.Read(text).Open!;
    }

    private static byte[] WithPublic(byte[] data, PublicKey key) => WithPublic(data, Encode(key));

    /// <summary>Appends the public key of version 2 of the format (RFC 5958 Sec 2), in place of one.</summary>
    private static byte[] WithPublic(byte[] data, byte[] shown)
    {
        var old = new AsnReader(data, AsnEncodingRules.DER).ReadSequence();
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            old.ReadInteger();
            writer.WriteInteger(1);
            writer.WriteEncodedValue(old.ReadEncodedValue().Span);
            writer.WriteEncodedValue(old.ReadEncodedValue().Span);
            writer.WriteBitString(shown, tag: new Asn1Tag(TagClass.ContextSpecific, 1));
        }
        return writer.Encode();
    }

    private static byte[] Encode(PublicKey key)
    {
        if (key.Rsa is not { } numbers)
        {
            return key.Ed25519Point ?? NistCurve.Encode(key.Ecdsa.Q);
        }
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteIntegerUnsigned(numbers.Modulus);
            writer.WriteIntegerUnsigned(numbers.Exponent);
        }
        return writer.Encode();
    }

    private static byte[] OtherPoint()
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return NistCurve.Encode(ec.ExportParameters(includePrivateParameters: false).Q);
    }

    /// <summary>Signs with something that is no signature.</summary>
    private sealed class WrongKey(PublicKey publicKey) : PrivateKey(publicKey)
    {
        public override void Dispose() { }

        protected override byte[] SignValue(string algorithm, ReadOnlySpan<byte> data) =>
            new byte[64];
    }
}
