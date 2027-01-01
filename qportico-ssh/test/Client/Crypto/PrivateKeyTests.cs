using System.Security.Cryptography;
using System.Text;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Keys;

namespace QPortico.Ssh.Tests.Client.Crypto;

public sealed class PrivateKeyTests
{
    private static readonly RSAParameters _rsa = NewRsa();

    public static TheoryData<string> Types =>
        ["ed25519", "nistp256", "nistp384", "nistp521", "rsa"];

    /// <summary>RFC 8032 Sec 7.1, the third test.</summary>
    [Fact]
    public void An_Ed25519_signature_is_the_published_one()
    {
        using var key = Ed25519PrivateKey.Create(
            Vectors.Bytes("c5aa8df43f9f837bedb7442f31dcb7b166d38535076f094b85ce3a2e0b4458f7")
        );

        Assert.Equal(
            Vectors.Bytes("fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025"),
            key.PublicKey.Ed25519Point
        );
        Assert.Equal(
            KeyBlobs.Signature(
                "ssh-ed25519",
                Vectors.Bytes(
                    """
                    6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac
                    18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a
                    """
                )
            ),
            key.Sign("ssh-ed25519", [0xaf, 0x82])
        );
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void Each_type_signs_for_its_public_key(string type)
    {
        using var key = Create(type);
        var data = Encoding.ASCII.GetBytes("mock data");
        foreach (
            var algorithm in type == "rsa"
                ? (string[])["rsa-sha2-256", "rsa-sha2-512"]
                : [key.PublicKey.Type]
        )
        {
            // About half of all ECDSA numbers need a zero in front, some are short.
            for (var i = 0; i < 40; i++)
            {
                var signature = key.Sign(algorithm, data);
                Signatures.Verify(key.PublicKey, algorithm, data, signature);
                Assert.Throws<ProtocolException>(() =>
                    Signatures.Verify(key.PublicKey, algorithm, "other"u8, signature)
                );
            }
        }
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void No_key_signs_with_an_algorithm_of_another_type(string type)
    {
        using var key = Create(type);
        var own = key.PublicKey.Type;
        foreach (var other in (string[])["ssh-ed25519", "ecdsa-sha2-nistp256", "ssh-rsa", "none"])
        {
            if (!other.StartsWith(own, StringComparison.Ordinal))
            {
                Assert.Throws<ArgumentException>(() => key.Sign(other, [1]));
            }
        }
    }

    /// <summary>A system can refuse SHA-1, so both ways are tested on each.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_RSA_key_signs_over_SHA_1(bool library)
    {
        using var key = (RsaPrivateKey)Create("rsa");
        var signature = library
            ? KeyBlobs.Signature("ssh-rsa", key.SignSha1WithLibrary("data"u8))
            : key.Sign("ssh-rsa", "data"u8);

        Signatures.Verify(key.PublicKey, "ssh-rsa", "data"u8, signature, allowSha1: true);
        Assert.Throws<ProtocolException>(() =>
            Signatures.Verify(key.PublicKey, "ssh-rsa", "data"u8, signature)
        );
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void A_disposed_key_is_zero_and_signs_nothing(string type)
    {
        using var watch = new SecretWatch();
        var key = Create(type);
        var algorithm = type == "rsa" ? "rsa-sha2-256" : key.PublicKey.Type;
        key.Sign(algorithm, [1]);
        Assert.True(watch.HoldsAnything);

        key.Dispose();

        Assert.False(watch.HoldsAnything);
        Assert.Throws<ObjectDisposedException>(() => key.Sign(algorithm, [1]));
        key.Dispose();
    }

    /// <summary>Each number of an RSA key wrong alone; what was made for it is cleared.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Numbers_of_RSA_that_do_not_fit_are_refused(int changed)
    {
        using var watch = new SecretWatch();
        byte[][] numbers =
        [
            _rsa.Modulus!,
            _rsa.Exponent!,
            _rsa.D!,
            _rsa.P!,
            _rsa.Q!,
            _rsa.InverseQ!,
        ];
        numbers[changed] = [.. numbers[changed]];
        // Stays odd, so that only the relation to the others is wrong.
        numbers[changed][^1] ^= 2;

        Assert.Throws<InvalidDataException>(() => Create(numbers));

        Assert.False(watch.HoldsAnything);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2_049)]
    public void Factors_of_RSA_that_are_none_are_refused(int bits)
    {
        byte[] factor = bits switch
        {
            0 => [],
            1 => [1],
            _ => [1, .. new byte[256]],
        };

        Assert.Throws<InvalidDataException>(() =>
            Create([_rsa.Modulus!, _rsa.Exponent!, _rsa.D!, factor, _rsa.Q!, _rsa.InverseQ!])
        );
        Assert.Throws<InvalidDataException>(() =>
            Create([_rsa.Modulus!, _rsa.Exponent!, _rsa.D!, _rsa.Modulus!, [1], [1]])
        );
    }

    [Fact]
    public void A_size_the_system_refuses_has_its_own_message()
    {
        var e = RsaPrivateKey.Refused(new CryptographicException("mock cause"));

        Assert.StartsWith("This system does not take an RSA key of this size.", e.Message);
        Assert.DoesNotContain("mock", e.Message);
    }

    [Theory]
    [InlineData("nistp256")]
    [InlineData("nistp384")]
    [InlineData("nistp521")]
    public void A_number_outside_the_curve_is_refused(string name)
    {
        var curve = FindCurve(name);
        var order = curve.Order.ToArray();
        var last = order.ToArray();
        last[^1]--;

        foreach (
            var number in (byte[][])
                [
                    [],
                    [0],
                    order,
                    [1, .. order],
                    [1, .. new byte[70]],
                ]
        )
        {
            using var watch = new SecretWatch();
            Assert.Throws<InvalidDataException>(() => EcdsaPrivateKey.Create(curve, number));
            Assert.False(watch.HoldsAnything);
        }
        using var one = EcdsaPrivateKey.Create(curve, [0, 0, 1]);
        using var most = EcdsaPrivateKey.Create(curve, last);
        Assert.True(KeyFiles.Signs(one));
        Assert.True(KeyFiles.Signs(most));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(64)]
    public void An_Ed25519_key_has_32_bytes(int length) =>
        Assert.Throws<InvalidDataException>(() => Ed25519PrivateKey.Create(new byte[length]));

    private static PrivateKey Create(string type) =>
        type switch
        {
            "ed25519" => Ed25519PrivateKey.Create(RandomNumberGenerator.GetBytes(32)),
            "rsa" => Create([
                _rsa.Modulus!,
                _rsa.Exponent!,
                _rsa.D!,
                _rsa.P!,
                _rsa.Q!,
                _rsa.InverseQ!,
            ]),
            _ => EcdsaPrivateKey.Create(FindCurve(type), RandomNumberGenerator.GetBytes(32)),
        };

    private static RsaPrivateKey Create(byte[][] numbers) =>
        RsaPrivateKey.Create(
            numbers[0],
            numbers[1],
            numbers[2],
            numbers[3],
            numbers[4],
            numbers[5]
        );

    private static NistCurve FindCurve(string name) =>
        name switch
        {
            "nistp256" => NistCurve.P256,
            "nistp384" => NistCurve.P384,
            _ => NistCurve.P521,
        };

    private static RSAParameters NewRsa()
    {
        using var rsa = RSA.Create(2_048);
        return rsa.ExportParameters(includePrivateParameters: true);
    }
}
