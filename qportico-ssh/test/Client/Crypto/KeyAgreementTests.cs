using System.Numerics;
using System.Security.Cryptography;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Pqc.Crypto.NtruPrime;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using Curve25519 = QPortico.Ssh.Client.Crypto.Curve25519;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>The key exchanges against published answers, and values no host may send.</summary>
public sealed class KeyAgreementTests
{
    /// <summary>Every name, with the bytes of our public value.</summary>
    public static TheoryData<string, int> Names =>
        new()
        {
            { "mlkem768x25519-sha256", 1_184 + 32 },
            { "sntrup761x25519-sha512", 1_158 + 32 },
            { "sntrup761x25519-sha512@openssh.com", 1_158 + 32 },
            { "curve25519-sha256", 32 },
            { "curve25519-sha256@libssh.org", 32 },
            { "ecdh-sha2-nistp256", 65 },
            { "ecdh-sha2-nistp384", 97 },
            { "ecdh-sha2-nistp521", 133 },
        };

    [Fact]
    public void X25519_gives_the_published_results_and_refuses_low_orders()
    {
        var refused = 0;
        foreach (var test in Vectors.Load("x25519_test"))
        {
#pragma warning disable CA2000 // The agreement disposes the key.
            using var agreement = new Curve25519(new X25519Key(test.Hex("private")));
#pragma warning restore CA2000
            if (test.HasFlag("ZeroSharedSecret"))
            {
                Assert.Throws<ProtocolException>(() => agreement.Agree(test.Hex("public")));
                refused++;
                continue;
            }
            using var shared = agreement.Agree(test.Hex("public"));
            Assert.Equal(Wired.Number(test.Hex("shared")), shared.Array);
        }
        Assert.True(refused > 10);
    }

    [Theory]
    [InlineData("ecdh_secp256r1_ecpoint_test", "P-256")]
    [InlineData("ecdh_secp384r1_ecpoint_test", "P-384")]
    [InlineData("ecdh_secp521r1_ecpoint_test", "P-521")]
    public void Nist_curves_give_the_published_results_and_refuse_other_points(
        string file,
        string name
    )
    {
        var curve = FindCurve(name);
        var refused = 0;
        foreach (var test in Vectors.Load(file))
        {
#pragma warning disable CA2000 // The agreement disposes the key.
            using var agreement = new NistEcdh(curve, ImportPrivate(curve, test.Hex("private")));
#pragma warning restore CA2000
            var host = test.Hex("public");
            if (!test.IsValid())
            {
                // Compressed points count too: SSH hosts do not send them.
                Assert.Throws<ProtocolException>(() => agreement.Agree(host));
                refused++;
                continue;
            }
            using var shared = agreement.Agree(host);
            Assert.Equal(Wired.Number(test.Hex("shared")), shared.Array);
        }
        Assert.True(refused > 10);
    }

    [Theory]
    [InlineData("P-256")]
    [InlineData("P-384")]
    [InlineData("P-521")]
    public void A_point_off_the_curve_is_refused(string name)
    {
        var curve = FindCurve(name);
        using var agreement = new NistEcdh(curve);
        using var other = new NistEcdh(curve);
        var point = other.PublicValue.ToArray();
        agreement.Agree(point).Dispose();

        Refused(agreement, [.. point[..^1], (byte)(point[^1] ^ 1)]);
        Refused(agreement, [4, .. new byte[point.Length - 1]]);
        Refused(agreement, [4, .. Enumerable.Repeat((byte)0xFF, point.Length - 1)]);
        Refused(agreement, [0]);
        // The right point in the hybrid form, which has a parity in its first byte.
        Refused(agreement, [(byte)(6 + (point[^1] & 1)), .. point[1..]]);
    }

    [Fact]
    public void Ml_kem_gives_the_published_results()
    {
        var damaged = 0;
        foreach (var test in Vectors.Load("mlkem_768_test"))
        {
            var seed = test.Hex("seed");
            if (seed.Length != 64)
            {
                continue; // We make the seed, so its length is not a host's to choose.
            }
            using var kem = new MlKem768(seed);
            Assert.Equal(test.Hex("ek"), kem.PublicKey);
            var ciphertext = test.Hex("c");
            if (!test.IsValid())
            {
                using var x = new X25519Key();
                using var hybrid = new HybridKem(kem, x, HashAlgorithmName.SHA256);
                Refused(hybrid, [.. ciphertext, .. x.PublicValue]);
                damaged++;
                continue;
            }
            using var secret = kem.Decapsulate(ciphertext);
            Assert.Equal(test.Hex("K"), secret.Array);
        }
        Assert.True(damaged > 10);
    }

    /// <summary>The end of RFC 9941 Appendix A; the document does not have the private keys.</summary>
    [Fact]
    public void A_hybrid_joins_the_post_quantum_secret_first_and_encodes_a_string()
    {
        using var shared = HybridKem.Combine(
            Vectors.Bytes("2c0c5a36e67770b4d8ab389a92963acd1082383640be2d660802b817cfebb9be"),
            Vectors.Bytes("9b737d41d6cfbb1256c58cad0a6ae2c9bf84a90a7291eb52e4c181c8d2447b56"),
            HashAlgorithmName.SHA512
        );

        var expected = Vectors.Bytes(
            """
            00000040425458446f22756304ded75a1f23fef9b18b36ebe0e6e260c3001263
            b0183f424907e6d822b3b76c6c3837b5b41fb0d07635c757e65efbefcb5bc38a
            1a15a96d
            """
        );
        Assert.Equal(expected, shared.Array);
    }

    /// <summary>A number would get a zero byte in front of a high bit, and lose one it has.</summary>
    [Fact]
    public void The_secret_of_a_hybrid_always_has_the_same_length()
    {
        for (byte i = 0; i < 100; i++)
        {
            using var shared = HybridKem.Combine([i], [i], HashAlgorithmName.SHA256);
            Assert.Equal(Wired.Strings(SHA256.HashData([i, i])), shared.Array);
        }
    }

    /// <summary>RFC 4253, 5656, 8268, 8731, 9941 and 10042 each name one.</summary>
    [Theory]
    [InlineData("mlkem768x25519-sha256", "SHA256")]
    [InlineData("sntrup761x25519-sha512", "SHA512")]
    [InlineData("sntrup761x25519-sha512@openssh.com", "SHA512")]
    [InlineData("curve25519-sha256", "SHA256")]
    [InlineData("curve25519-sha256@libssh.org", "SHA256")]
    [InlineData("ecdh-sha2-nistp256", "SHA256")]
    [InlineData("ecdh-sha2-nistp384", "SHA384")]
    [InlineData("ecdh-sha2-nistp521", "SHA512")]
    [InlineData("diffie-hellman-group16-sha512", "SHA512")]
    [InlineData("diffie-hellman-group14-sha256", "SHA256")]
    [InlineData("diffie-hellman-group14-sha1", "SHA1")]
    [InlineData("diffie-hellman-group1-sha1", "SHA1")]
    public void Each_exchange_has_its_hash(string name, string hash)
    {
        using var agreement = KeyAgreement.Create(name);
        Assert.Equal(hash, agreement.Hash.Name);
        if (name.StartsWith("diffie", StringComparison.Ordinal))
        {
            var expected = name.Split('-')[2] switch
            {
                "group1" => 128,
                "group14" => 256,
                _ => 512,
            };
            var size = agreement.PublicValue.Span.TrimStart((byte)0).Length;
            Assert.InRange(size, expected - 6, expected);
        }
    }

    [Fact]
    public void A_hybrid_agrees_with_a_host_that_encapsulates()
    {
        using var hybrid = KeyAgreement.Create("sntrup761x25519-sha512");
        var ours = hybrid.PublicValue.ToArray();
        var sealedSecret = new SNtruPrimeKemGenerator(KeyAgreement.Random).GenerateEncapsulated(
            new SNtruPrimePublicKeyParameters(SNtruPrimeParameters.sntrup761, ours[..^32])
        );
        using var host = new X25519Key();
        using var classical = host.Agree(ours.AsSpan()[^32..]);
        using var expected = HybridKem.Combine(
            sealedSecret.GetSecret(),
            classical.Span,
            HashAlgorithmName.SHA512
        );
        byte[] answer = [.. sealedSecret.GetEncapsulation(), .. host.PublicValue];

        using var shared = hybrid.Agree(answer);

        Assert.Equal(expected.Array, shared.Array);
        // The classical half is checked inside a hybrid too.
        Refused(hybrid, [.. answer[..^32], .. new byte[32]]);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void A_value_of_another_length_is_refused(string name, int length)
    {
        using var agreement = KeyAgreement.Create(name);

        Assert.Equal(length, agreement.PublicValue.Length);
        var expected = name switch
        {
            "mlkem768x25519-sha256" => 1_088 + 32,
            _ when name.StartsWith("sntrup", StringComparison.Ordinal) => 1_039 + 32,
            _ => length,
        };
        // The base point of X25519, and 4 in front for the NIST curves.
        var value = new byte[expected + 1];
        value[0] = 4;
        value[expected - 32] = name.StartsWith("ecdh", StringComparison.Ordinal)
            ? (byte)4
            : (byte)9;
        foreach (var each in new[] { 0, 1, expected - 1, expected + 1 })
        {
            var part = value[..each];
            var failure = Assert.Throws<ProtocolException>(() => agreement.Agree(part));
            // Refused by our check, before a library sees it.
            Assert.Null(failure.InnerException);
            Assert.DoesNotContain(
                name.Contains("761") || name.Contains("768") ? "X25519" : "not on",
                failure.Message
            );
        }
    }

    [Fact]
    public void An_unknown_name_is_an_error_of_the_caller() =>
        Assert.Throws<ArgumentException>(() => KeyAgreement.Create("curve25519"));

    /// <summary>
    /// The primes by the formulas of RFC 2409 Sec 6.2 and RFC 3526 Sec 3 and 5, with pi computed here.
    /// </summary>
    [Theory]
    [InlineData(1_024, 129_093)]
    [InlineData(2_048, 124_476)]
    [InlineData(4_096, 240_904)]
    public void The_groups_have_the_primes_of_their_document(int bits, int offset)
    {
        var expected =
            BigInteger.Pow(2, bits)
            - BigInteger.Pow(2, bits - 64)
            - 1
            + (BigInteger.Pow(2, 64) * (PiDigits.Whole(bits - 130) + offset));

        Assert.Equal(expected, Prime(bits));
    }

    [Fact]
    public void Group_14_gives_the_published_public_values()
    {
        foreach (var test in Vectors.Load("acvp_safe_primes"))
        {
            using var agreement = ModpDh.Group14(new(1, test.Hex("x")));
            Assert.Equal(test.Hex("y"), agreement.PublicValue.Span.TrimStart((byte)0).ToArray());
        }
    }

    /// <summary>The host's side is computed with .NET's numbers, ours with BouncyCastle's.</summary>
    [Theory]
    [InlineData(1_024)]
    [InlineData(2_048)]
    [InlineData(4_096)]
    public void A_finite_field_agrees_with_a_second_implementation(int bits)
    {
        var prime = Prime(bits);
        using var agreement = Group(bits);
        var ours = new BigInteger(agreement.PublicValue.Span, isBigEndian: true);
        var x = new BigInteger(RandomNumberGenerator.GetBytes(32), isUnsigned: true);
        var host = BigInteger.ModPow(2, x, prime);

        using var shared = agreement.Agree(host.ToByteArray(isBigEndian: true));

        var expected = BigInteger.ModPow(ours, x, prime).ToByteArray(isBigEndian: true);
        Assert.Equal(Wired.Strings(expected), shared.Array);
    }

    [Theory]
    [InlineData(1_024)]
    [InlineData(2_048)]
    [InlineData(4_096)]
    public void A_finite_field_value_out_of_range_is_refused(int bits)
    {
        var prime = Prime(bits);
        using var agreement = Group(bits);

        BigInteger[] refused = [-1, 0, 1, prime - 1, prime, prime + 2, prime * 2, prime - 2];
        foreach (var value in refused)
        {
            Refused(agreement, value.ToByteArray(isBigEndian: true));
        }
        foreach (var value in new[] { 0, 1, prime - 1, prime })
        {
            var bytes = value.IsZero ? [] : value.ToByteArray(isBigEndian: true);
            var failure = Assert.Throws<ProtocolException>(() => agreement.Agree(bytes));
            // By our check; BouncyCastle has one of its own behind it.
            Assert.Null(failure.InnerException);
        }
        Refused(agreement, []);
        Refused(agreement, [0, 2]);
        agreement.Agree([2]).Dispose();
        agreement.Agree([4]).Dispose();
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Each_pair_is_new(string name, int length)
    {
        using var one = KeyAgreement.Create(name);
        using var other = KeyAgreement.Create(name);

        Assert.Equal(length, one.PublicValue.Length);
        Assert.NotEqual(one.PublicValue.ToArray(), other.PublicValue.ToArray());
        // Both halves of a hybrid.
        Assert.NotEqual(one.PublicValue[^32..].ToArray(), other.PublicValue[^32..].ToArray());
    }

    private static void Refused(KeyAgreement agreement, byte[] value) =>
        Assert.Throws<ProtocolException>(() => agreement.Agree(value));

    private static ModpDh Group(int bits) =>
        bits switch
        {
            1_024 => ModpDh.Group1(),
            2_048 => ModpDh.Group14(),
            _ => ModpDh.Group16(),
        };

    private static BigInteger Prime(int bits)
    {
        var group = bits switch
        {
            1_024 => DHStandardGroups.rfc2409_1024,
            2_048 => DHStandardGroups.rfc3526_2048,
            _ => DHStandardGroups.rfc3526_4096,
        };
        return new BigInteger(group.P.ToByteArrayUnsigned(), isUnsigned: true, isBigEndian: true);
    }

    private static NistCurve FindCurve(string name) =>
        name switch
        {
            "P-256" => NistCurve.P256,
            "P-384" => NistCurve.P384,
            _ => NistCurve.P521,
        };

    private static ECDiffieHellman ImportPrivate(NistCurve curve, byte[] value)
    {
        var d = value.AsSpan().TrimStart((byte)0).ToArray();
        var name = $"P-{curve.Bits}";
        var point = ECNamedCurveTable.GetByName(name).G.Multiply(new(1, d)).Normalize();
        return ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = curve.Curve,
                D = [.. new byte[curve.FieldSize - d.Length], .. d],
                Q = new ECPoint
                {
                    X = point.AffineXCoord.GetEncoded(),
                    Y = point.AffineYCoord.GetEncoded(),
                },
            }
        );
    }
}
