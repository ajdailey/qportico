using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Org.BouncyCastle.Math.EC.Rfc8032;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Signatures against published answers, and what may never count as one.</summary>
public sealed class SignatureTests
{
    private static readonly byte[] _data = "the exchange hash"u8.ToArray();

    private static readonly (string Hash, string Algorithm)[] _rsaHashes =
    [
        ("sha256", "rsa-sha2-256"),
        ("sha512", "rsa-sha2-512"),
    ];

    /// <summary>Holds the vectors of RFC 8032 too. Keys of a low or mixed order are refused.</summary>
    [Fact]
    public void Ed25519_gives_the_published_results()
    {
        Check(
            "ed25519_test",
            test => KeyBlobs.Ed25519(test.Hex("pk")),
            test => KeyBlobs.Signature("ssh-ed25519", test.Hex("sig")),
            "ssh-ed25519"
        );
    }

    [Theory]
    [InlineData("ecdsa_secp256r1_sha256_p1363_test", "nistp256", 32)]
    [InlineData("ecdsa_secp384r1_sha384_p1363_test", "nistp384", 48)]
    [InlineData("ecdsa_secp521r1_sha512_p1363_test", "nistp521", 66)]
    public void Ecdsa_gives_the_published_results(string file, string curve, int size)
    {
        var algorithm = "ecdsa-sha2-" + curve;
        Check(
            file,
            test => KeyBlobs.Ecdsa(curve, test.Hex("uncompressed")),
            test =>
            {
                var value = test.Hex("sig");
                var half = Math.Min(size, value.Length / 2);
                var (r, s) = (value.AsMemory(0, half), value.AsMemory(half));
                byte[] numbers = [.. Wired.Number(r.Span), .. Wired.Number(s.Span)];
                return KeyBlobs.Signature(algorithm, numbers);
            },
            algorithm
        );
    }

    [Theory]
    [InlineData("rsa_signature_2048_sha256_test", "rsa-sha2-256")]
    [InlineData("rsa_signature_4096_sha512_test", "rsa-sha2-512")]
    public void Rsa_gives_the_published_results(string file, string algorithm) =>
        Check(
            file,
            test => KeyBlobs.Rsa(test.Hex("publicExponent"), test.Hex("modulus")),
            test => KeyBlobs.Signature(algorithm, test.Hex("sig")),
            algorithm
        );

    /// <summary>
    /// Keys of a size that no system rule foresees exist. Windows generates RSA keys in steps of 64 bits
    /// only, so these are fixed. BouncyCastle shows that the data is right when a system refuses a size.
    /// </summary>
    [Theory]
    [InlineData(1_032)]
    [InlineData(2_040)]
    [InlineData(2_047)]
    [InlineData(2_050)]
    [InlineData(3_000)]
    public void Rsa_keys_of_any_size_verify(int bits)
    {
        var test = Assert.Single(Vectors.Load("rsa_sizes"), test =>
            test.GetProperty("bits").GetInt32() == bits
        );
        var (exponent, modulus) = (test.Hex("publicExponent"), test.Hex("modulus"));
        var data = test.Hex("msg");
        var key = PublicKey.Parse(KeyBlobs.Rsa(exponent, modulus), leastRsaBits: 1_024);
        Assert.Equal(bits, key.Bits);
        foreach (var (hash, algorithm) in _rsaHashes)
        {
            var value = test.Hex(hash);
            Assert.True(KeyBlobs.IsSignedRsa(exponent, modulus, hash, data, value), hash);

            Signatures.Verify(key, algorithm, data, KeyBlobs.Signature(algorithm, value));

            foreach (var at in new[] { 1, value.Length / 2, value.Length - 1 })
            {
                var changed = value.ToArray();
                changed[at] ^= 1;
                var failure = Assert.Throws<ProtocolException>(() =>
                    Signatures.Verify(key, algorithm, data, KeyBlobs.Signature(algorithm, changed))
                );
                Assert.Contains("is wrong", failure.Message);
            }
        }
    }

    [Fact]
    public void A_signature_names_its_algorithm()
    {
        using var rsa = RSA.Create(2_048);
        var key = Parse(rsa);
        var value = Sign(rsa, HashAlgorithmName.SHA256);
        Signatures.Verify(key, "rsa-sha2-256", _data, Named("rsa-sha2-256"));

        // The value is right each time; only a name is not the one that was negotiated.
        Refused(key, "rsa-sha2-512", Named("rsa-sha2-256"));
        Refused(key, "rsa-sha2-256", Named("rsa-sha2-512"));
        Refused(key, "rsa-sha2-256", Named("ssh-rsa"));
        Refused(key, "ssh-rsa", Named("ssh-rsa"));
        Refused(key, "ssh-ed25519", Named("ssh-ed25519"));

        byte[] Named(string name) => KeyBlobs.Signature(name, value);
    }

    [Fact]
    public void Sha1_is_refused()
    {
        using var rsa = RSA.Create(2_048);
        var value = Sign(rsa, HashAlgorithmName.SHA1);

        Refused(Parse(rsa), "ssh-rsa", KeyBlobs.Signature("ssh-rsa", value));
        Refused(Parse(rsa), "rsa-sha2-256", KeyBlobs.Signature("rsa-sha2-256", value));
    }

    /// <summary>For one host the caller can allow it. Only the hash changes, and no other rule.</summary>
    [Theory]
    [InlineData(1_024)]
    [InlineData(2_048)]
    public void Sha1_counts_only_where_it_is_allowed(int bits)
    {
        using var rsa = RSA.Create(bits);
        var key = Parse(rsa, leastBits: 1_024);
        var value = Sign(rsa, HashAlgorithmName.SHA1);
        var signature = KeyBlobs.Signature("ssh-rsa", value);

        Signatures.Verify(key, "ssh-rsa", _data, signature, allowSha1: true);

        var refused = Refused(key, "ssh-rsa", signature);
        Assert.Contains("SHA-1", refused.Message);
        RefusedToo("ssh-rsa", KeyBlobs.Signature("rsa-sha2-256", value));
        RefusedToo("rsa-sha2-256", signature);
        RefusedToo("rsa-sha2-256", KeyBlobs.Signature("rsa-sha2-256", value));
        RefusedToo("ssh-rsa", KeyBlobs.Signature("ssh-rsa", Sign(rsa, HashAlgorithmName.SHA256)));
        RefusedToo("ssh-rsa", KeyBlobs.Signature("ssh-rsa", [0, .. value]));
        RefusedToo("ssh-rsa", KeyBlobs.Signature("ssh-rsa", []));
        for (var at = 0; at < value.Length; at += 13)
        {
            var changed = value.ToArray();
            changed[at] ^= 1;
            RefusedToo("ssh-rsa", KeyBlobs.Signature("ssh-rsa", changed));
        }
        Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(key, "ssh-rsa", "other data"u8, signature, allowSha1: true)
        );
        var (other, _) = MakeEd25519();
        Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(other, "ssh-rsa", _data, signature, allowSha1: true)
        );

        void RefusedToo(string algorithm, byte[] wrong) =>
            Assert.Throws<ProtocolException>(() =>
                Signatures.Verify(key, algorithm, _data, wrong, allowSha1: true)
            );
    }

    /// <summary>
    /// What a signature with SHA-1 decrypts to must be the whole padding: a check that skips a short
    /// one lets anybody sign for a key with the exponent 3.
    /// </summary>
    [Theory]
    [InlineData("right", true)]
    [InlineData("short", false)]
    [InlineData("type", false)]
    [InlineData("hash", false)]
    [InlineData("front", false)]
    public void Sha1_needs_the_whole_padding(string form, bool accepted)
    {
        using var rsa = RSA.Create(1_024);
        var numbers = rsa.ExportParameters(true);
#pragma warning disable CA5350 // The hash under test.
        byte[] hash = [.. Vectors.Bytes("3021300906052b0e03021a05000414"), .. SHA1.HashData(_data)];
#pragma warning restore CA5350
        var filled = Enumerable.Repeat((byte)0xFF, 128 - 3 - hash.Length).ToArray();
        byte[] block = form switch
        {
            "short" => [0, 1, .. filled[..8], 0, .. hash, .. new byte[filled.Length - 8]],
            "type" => [0, 2, .. filled, 0, .. hash],
            "hash" => [0, 1, .. filled, 0, .. hash[..^1], (byte)(hash[^1] ^ 1)],
            "front" => [1, 1, .. filled, 0, .. hash],
            _ => [0, 1, .. filled, 0, .. hash],
        };
        var value = BigInteger.ModPow(
            new BigInteger(block, isUnsigned: true, isBigEndian: true),
            new BigInteger(numbers.D, isUnsigned: true, isBigEndian: true),
            new BigInteger(numbers.Modulus, isUnsigned: true, isBigEndian: true)
        );
        var signature = KeyBlobs.Signature(
            "ssh-rsa",
            value.ToByteArray(isUnsigned: true, isBigEndian: true)
        );
        void Verify() =>
            Signatures.Verify(Parse(rsa, 1_024), "ssh-rsa", _data, signature, allowSha1: true);

        if (accepted)
        {
            Verify();
        }
        else
        {
            Assert.Throws<ProtocolException>(Verify);
        }
    }

    /// <summary>BouncyCastle refuses such a key itself, with an exception of its own.</summary>
    [Fact]
    public void A_modulus_with_a_small_factor_gives_the_protocol_error()
    {
        // 2^2047 + 1 is a multiple of 3.
        var key = PublicKey.Parse(KeyBlobs.Rsa([1, 0, 1], PublicKeyTests.Modulus(2_048)));

        Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(
                key,
                "ssh-rsa",
                _data,
                KeyBlobs.Signature("ssh-rsa", [1]),
                allowSha1: true
            )
        );
    }

    /// <summary>The check of a longer key would keep a processor busy for up to 20 seconds.</summary>
    [Theory]
    [InlineData(4_096, "small factor")]
    [InlineData(4_104, "too long")]
    public void Sha1_has_a_limit_for_the_key(int bits, string reason)
    {
        var key = PublicKey.Parse(KeyBlobs.Rsa([1, 0, 1], PublicKeyTests.Modulus(bits)));

        var failure = Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(
                key,
                "ssh-rsa",
                _data,
                KeyBlobs.Signature("ssh-rsa", [1]),
                allowSha1: true
            )
        );

        Assert.Contains(reason, failure.Message);
    }

    [Fact]
    public void A_key_signs_only_with_the_algorithm_of_its_type()
    {
        var (key, signature) = MakeEd25519();
        Signatures.Verify(key, "ssh-ed25519", _data, signature);

        var value = signature[^64..];
        foreach (var other in new[] { "ecdsa-sha2-nistp256", "rsa-sha2-256", "ssh-rsa", "none" })
        {
            Refused(key, other, KeyBlobs.Signature(other, value));
        }
    }

    [Fact]
    public void Nothing_may_follow_a_signature_or_be_missing()
    {
        var (key, signature) = MakeEd25519();
        Refused(key, "ssh-ed25519", [.. signature, 0]);
        Refused(key, "ssh-ed25519", KeyBlobs.Signature("ssh-ed25519", [.. signature[^64..], 0]));
        var large = Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(key, "ssh-ed25519", _data, new byte[WireLimits.Signature + 1])
        );
        Assert.Contains("4097 bytes", large.Message);
        for (var length = 0; length < signature.Length; length++)
        {
            Refused(key, "ssh-ed25519", signature[..length]);
        }
        Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(key, "ssh-ed25519", "other data"u8, signature)
        );
    }

    [Fact]
    public void Ecdsa_numbers_are_in_their_shortest_form_and_nothing_follows()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = ecdsa.ExportParameters(false).Q;
        var key = PublicKey.Parse(KeyBlobs.Ecdsa("nistp256", [4, .. q.X!, .. q.Y!]));
        var value = ecdsa.SignData(_data, HashAlgorithmName.SHA256);
        var (r, s) = (value[..32], value[32..]);

        Signatures.Verify(key, key.Type, _data, Both(Wired.Number(r), Wired.Number(s)));

        Refused(key, key.Type, Both(Wired.Number(r), [.. Wired.Number(s), 0]));
        Refused(key, key.Type, Both(Wired.Strings([0, 0, .. r]), Wired.Number(s)));
        Refused(key, key.Type, Both(Wired.Number([1, .. r]), Wired.Number(s)));
        Refused(key, key.Type, Both(Wired.Number(r), Wired.Number([1, .. s])));
        Refused(key, key.Type, Both(Wired.Number([]), Wired.Number([])));
        Refused(key, key.Type, KeyBlobs.Signature(key.Type, value));

        byte[] Both(byte[] one, byte[] other) => KeyBlobs.Signature(key.Type, [.. one, .. other]);
    }

    /// <summary>Some programs drop the zero bytes in front of an RSA signature.</summary>
    [Fact]
    public void An_rsa_signature_may_lack_its_leading_zeros_but_not_have_more()
    {
        using var rsa = RSA.Create(2_048);
        var key = Parse(rsa);
        byte[] data;
        byte[] value;
        // One signature in 256 starts with a zero byte.
        var next = 0;
        do
        {
            data = BitConverter.GetBytes(next++);
            value = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        } while (value[0] != 0);

        Signatures.Verify(key, "rsa-sha2-256", data, KeyBlobs.Signature("rsa-sha2-256", value));
        var shorter = KeyBlobs.Signature("rsa-sha2-256", value[1..]);
        Signatures.Verify(key, "rsa-sha2-256", data, shorter);
        var longer = KeyBlobs.Signature("rsa-sha2-256", [0, .. value]);
        Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(key, "rsa-sha2-256", data, longer)
        );
    }

    /// <summary>
    /// The same signature with the modulus added is right by the calculation alone. The text shows that
    /// our check refuses it: some systems would, and macOS does not.
    /// </summary>
    [Fact]
    public void An_rsa_signature_is_below_the_modulus()
    {
        using var rsa = RSA.Create(2_048);
        var key = Parse(rsa);
        var modulus = Number(rsa.ExportParameters(false).Modulus!);
        byte[] data;
        BigInteger value;
        // The sum fits into the 256 bytes only for a small signature.
        var next = 0;
        do
        {
            data = BitConverter.GetBytes(next++);
            value = Number(rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        } while ((value + modulus).GetByteCount(isUnsigned: true) > 256);

        Signatures.Verify(key, "rsa-sha2-256", data, Encode(value));
        foreach (var number in new[] { value + modulus, modulus, modulus + 1 })
        {
            var failure = Assert.Throws<ProtocolException>(() =>
                Signatures.Verify(key, "rsa-sha2-256", data, Encode(number))
            );
            Assert.Contains("not below the modulus", failure.Message);
        }
        var below = Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(key, "rsa-sha2-256", data, Encode(modulus - 1))
        );
        Assert.Contains("is wrong", below.Message);

        static BigInteger Number(byte[] bytes) => new(bytes, isUnsigned: true, isBigEndian: true);

        static byte[] Encode(BigInteger number) =>
            KeyBlobs.Signature(
                "rsa-sha2-256",
                number.ToByteArray(isUnsigned: true, isBigEndian: true)
            );
    }

    private static void Check(
        string file,
        Func<JsonElement, byte[]> key,
        Func<JsonElement, byte[]> signature,
        string algorithm
    )
    {
        var (valid, refused) = (0, 0);
        foreach (var test in Vectors.Load(file))
        {
            // Without the NULL in the padding a system may accept or refuse. In SSH the numbers of
            // an ECDSA signature have no fixed size, so those tests say nothing.
            if (test.HasFlag("MissingNull") || test.HasFlag("SignatureSize"))
            {
                continue;
            }
            void Verify() =>
                Signatures.Verify(
                    PublicKey.Parse(key(test)),
                    algorithm,
                    test.Hex("msg"),
                    signature(test)
                );
            var id = test.GetProperty("tcId").GetInt32().ToString(CultureInfo.InvariantCulture);
            var failure = Record.Exception(Verify);
            if (test.IsValid())
            {
                Assert.True(failure is null, $"Test {id}: {failure}");
                valid++;
            }
            else
            {
                Assert.True(failure is ProtocolException, $"Test {id}: {failure}");
                refused++;
            }
        }
        Assert.True(valid >= 5 && refused >= 20, $"{valid} valid, {refused} refused");
    }

    private static (PublicKey Key, byte[] Signature) MakeEd25519()
    {
        var secret = RandomNumberGenerator.GetBytes(Ed25519.SecretKeySize);
        var point = new byte[Ed25519.PublicKeySize];
        Ed25519.GeneratePublicKey(secret, point);
        var value = new byte[Ed25519.SignatureSize];
        Ed25519.Sign(secret, _data, value);
        return (PublicKey.Parse(KeyBlobs.Ed25519(point)), KeyBlobs.Signature("ssh-ed25519", value));
    }

    private static PublicKey Parse(RSA rsa, int leastBits = PublicKey.LeastRsaBits)
    {
        var numbers = rsa.ExportParameters(false);
        return PublicKey.Parse(KeyBlobs.Rsa(numbers.Exponent!, numbers.Modulus!), leastBits);
    }

    private static byte[] Sign(RSA rsa, HashAlgorithmName hash) =>
        KeyBlobs.SignRsa(rsa, hash, _data);

    private static ProtocolException Refused(PublicKey key, string algorithm, byte[] signature) =>
        Assert.Throws<ProtocolException>(() => Signatures.Verify(key, algorithm, _data, signature));
}
