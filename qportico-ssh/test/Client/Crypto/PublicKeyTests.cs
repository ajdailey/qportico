using System.Security.Cryptography;
using Org.BouncyCastle.Math.EC.Rfc8032;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Which keys count as keys.</summary>
public sealed class PublicKeyTests
{
    /// <summary>The key of RFC 8032 Sec 7.1, test 1, with the fingerprint ssh-keygen gives it.</summary>
    private static readonly byte[] _ed25519 = Vectors.Bytes(
        "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a"
    );

    private static readonly byte[] _exponent = [1, 0, 1];

    [Fact]
    public void An_ed25519_key_has_the_fingerprint_of_ssh_keygen()
    {
        var blob = KeyBlobs.Ed25519(_ed25519);

        var key = PublicKey.Parse(blob);

        Assert.Equal("ssh-ed25519", key.Type);
        Assert.Equal(256, key.Bits);
        Assert.Equal(blob, key.Blob.ToArray());
        Assert.Equal("SHA256:bbXpuKG6zhzdmnxq256TlqzFBzRl2f6OOg722cYNbU8", key.Fingerprint);
    }

    /// <summary>All points of a low order, in the forms RFC 8032 can decode, and other damage.</summary>
    [Theory]
    [InlineData("0100000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("ecffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff7f")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000080")]
    [InlineData("26e8958fc2b227b045c3f489f2ef98f0d5dfac05d3c63339b13802886d53fc05")]
    [InlineData("26e8958fc2b227b045c3f489f2ef98f0d5dfac05d3c63339b13802886d53fc85")]
    [InlineData("c7176a703d4dd84fba3c0b760d10670f2a2053fa2c39ccc64ec7fd7792ac037a")]
    [InlineData("c7176a703d4dd84fba3c0b760d10670f2a2053fa2c39ccc64ec7fd7792ac03fa")]
    [InlineData("0200000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff")]
    [InlineData("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f70751")]
    [InlineData("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a00")]
    [InlineData("")]
    public void An_ed25519_point_that_no_key_has_is_refused(string point) =>
        Refused(KeyBlobs.Ed25519(Vectors.Bytes(point)));

    [Theory]
    [InlineData("nistp256", 256)]
    [InlineData("nistp384", 384)]
    [InlineData("nistp521", 521)]
    public void An_ecdsa_point_must_be_on_its_curve_and_uncompressed(string name, int bits)
    {
        using var ecdsa = ECDsa.Create(
            bits switch
            {
                256 => ECCurve.NamedCurves.nistP256,
                384 => ECCurve.NamedCurves.nistP384,
                _ => ECCurve.NamedCurves.nistP521,
            }
        );
        var q = ecdsa.ExportParameters(false).Q;
        byte[] point = [4, .. q.X!, .. q.Y!];

        var key = PublicKey.Parse(KeyBlobs.Ecdsa(name, point));

        Assert.Equal("ecdsa-sha2-" + name, key.Type);
        Assert.Equal(bits, key.Bits);
        Refused(KeyBlobs.Ecdsa(name, [.. point[..^1], (byte)(point[^1] ^ 1)]));
        Refused(KeyBlobs.Ecdsa(name, [(byte)(2 + (point[^1] & 1)), .. q.X!]));
        Refused(KeyBlobs.Ecdsa(name, [(byte)(6 + (point[^1] & 1)), .. point[1..]]));
        Refused(KeyBlobs.Ecdsa(name, point[..^1]));
        Refused(KeyBlobs.Ecdsa(name, [.. point, 0]));
        Refused(KeyBlobs.Ecdsa(name, [0]));
        Refused(KeyBlobs.Ecdsa(name, []));
        // The type and the curve named inside must be the same.
        var type = System.Text.Encoding.ASCII.GetBytes("ecdsa-sha2-" + name);
        Refused(Wired.Strings(type, "nistp999"u8.ToArray(), point));
    }

    [Theory]
    [InlineData(1_023, false)]
    [InlineData(1_024, false)]
    [InlineData(2_040, false)]
    [InlineData(2_047, false)]
    [InlineData(2_048, true)]
    [InlineData(2_049, true)]
    [InlineData(4_096, true)]
    [InlineData(16_384, true)]
    [InlineData(16_385, false)]
    public void An_rsa_key_has_2048_to_16384_bits(int bits, bool accepted)
    {
        var blob = KeyBlobs.Rsa(_exponent, Modulus(bits));

        if (accepted)
        {
            Assert.Equal(bits, PublicKey.Parse(blob).Bits);
        }
        else if (bits < 2_048)
        {
            Assert.Equal(bits, Short(blob, 2_048));
            // The limit for one host is the caller's.
            Assert.Equal(bits, PublicKey.Parse(blob, leastRsaBits: bits).Bits);
            Assert.Equal(bits, Short(blob, bits + 1));
        }
        else
        {
            Refused(blob);
        }

        static int Short(byte[] blob, int least) =>
            Assert.Throws<ShortKeyException>(() => PublicKey.Parse(blob, least)).Bits;
    }

    [Fact]
    public void The_numbers_of_an_rsa_key_must_be_odd_and_the_exponent_short()
    {
        var modulus = Modulus(2_048);
        PublicKey.Parse(KeyBlobs.Rsa([3], modulus));
        PublicKey.Parse(KeyBlobs.Rsa([0x7F, .. new byte[6], 1], modulus));

        Refused(KeyBlobs.Rsa([], modulus));
        Refused(KeyBlobs.Rsa([1], modulus));
        Refused(KeyBlobs.Rsa([2], modulus));
        Refused(KeyBlobs.Rsa([1, .. new byte[7], 1], modulus));
        Refused(KeyBlobs.Rsa(_exponent, [.. modulus[..^1], 2]));
        Refused(KeyBlobs.Rsa(_exponent, []));
        // Zero bytes in front would give one key two encodings.
        Refused(Wired.Strings("ssh-rsa"u8.ToArray(), _exponent, [0, 0, .. modulus]));
        Refused(Wired.Strings("ssh-rsa"u8.ToArray(), _exponent, modulus));
        Refused(Wired.Strings("ssh-rsa"u8.ToArray(), [0, 3], [0, .. modulus]));
    }

    [Theory]
    [InlineData("ssh-dss")]
    [InlineData("rsa-sha2-256")]
    [InlineData("ssh-ed25519-cert-v01@openssh.com")]
    [InlineData("sk-ssh-ed25519@openssh.com")]
    [InlineData("ssh-ed448")]
    public void Another_type_is_refused(string type) =>
        Assert.Throws<UnknownKeyTypeException>(() =>
            PublicKey.Parse(Wired.Strings(System.Text.Encoding.ASCII.GetBytes(type), _ed25519))
        );

    [Fact]
    public void A_type_without_a_name_is_refused() => Refused(Wired.Strings([], _ed25519));

    [Fact]
    public void Nothing_may_follow_a_key_and_none_is_longer_than_4096_bytes()
    {
        Refused([.. KeyBlobs.Ed25519(_ed25519), 0]);
        Refused([.. KeyBlobs.Rsa(_exponent, Modulus(2_048)), 0]);
        var failure = Refused(new byte[WireLimits.PublicKey + 1]);
        Assert.Contains("4097", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_shorter_key_is_refused()
    {
        foreach (
            var blob in new[]
            {
                KeyBlobs.Ed25519(_ed25519),
                KeyBlobs.Rsa(_exponent, Modulus(2_048)),
            }
        )
        {
            for (var length = 0; length < blob.Length; length++)
            {
                Refused(blob[..length]);
            }
        }
    }

    /// <summary>A key from a private key is in the group the full check asks for.</summary>
    [Fact]
    public void Every_new_ed25519_key_is_accepted()
    {
        for (var i = 0; i < 200; i++)
        {
            var point = new byte[Ed25519.PublicKeySize];
            Ed25519.GeneratePublicKey(RandomNumberGenerator.GetBytes(32), point);
            PublicKey.Parse(KeyBlobs.Ed25519(point));
        }
    }

    /// <summary>An odd number of a size; no check asks whether it is a product of two primes.</summary>
    internal static byte[] Modulus(int bits)
    {
        var modulus = new byte[(bits + 7) / 8];
        modulus[0] = (byte)(1 << ((bits - 1) % 8));
        modulus[^1] |= 1;
        return modulus;
    }

    private static ProtocolException Refused(byte[] blob) =>
        Assert.Throws<ProtocolException>(() => PublicKey.Parse(blob));
}
