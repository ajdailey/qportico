using System.Buffers.Binary;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>The ciphers against published answers, and against BouncyCastle where none exist.</summary>
public sealed class CipherAnswerTests
{
    /// <summary>draft-ietf-sshm-chacha20-poly1305-04 Appendix A.</summary>
    [Fact]
    public void ChaCha20_gives_the_packet_of_its_document()
    {
        var key = Vectors.Bytes(
            """
            8bbff6855fc102338c373e73aac0c914f076a905b2444a32eecaffeae22becc5
            e9b7a7a5825a8249346ec1c28301cf394543fc7569887d76e168f37562ac0740
            """
        );
        var plain = Vectors.Bytes(
            """
            00000048065e00000000000000384c6f72656d20697073756d20646f6c6f7220
            73697420616d65742c20636f6e7365637465747572206164697069736963696e
            6720656c69744e43e804dc6c
            """
        );
        var expected = Vectors.Bytes(
            """
            2c3ecce4a5bc05895bf07a7ba956b6c68829ac7c83b780b7000ecde745afc705
            bbc378ce03a280236b87b53bed5839662302b164b6286a48cd1e097138e3cb90
            9b8b2b829dd18d2a35ff82d995349e855bf02c298ef775f2d1a7e8b8
            """
        );
        using var sender = new ChaChaCipher(key);
        using var receiver = new ChaChaCipher(key);

        Assert.Equal(expected, CipherCases.Protect(sender, 7, plain, tagSize: 16));
        Assert.Equal(plain[5..^6], receiver.Receive(7, expected, out _));
    }

    /// <summary>NIST SP 800-38A Sec F.5.1, F.5.3 and F.5.5.</summary>
    [Theory]
    [InlineData(
        "2b7e151628aed2a6abf7158809cf4f3c",
        "874d6191b620e3261bef6864990db6ce9806f66b7970fdff8617187bb9fffdff"
            + "5ae4df3edbd5d35e5b4f09020db03eab1e031dda2fbe03d1792170a0f3009cee"
    )]
    [InlineData(
        "8e73b0f7da0e6452c810f32b809079e562f8ead2522c6b7b",
        "1abc932417521ca24f2b0459fe7e6e0b090339ec0aa6faefd5ccc2c6f4ce8e94"
            + "1e36b26bd1ebc670d1bd1d665620abf74f78a7f6d29809585a97daec58c6b050"
    )]
    [InlineData(
        "603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4",
        "601ec313775789a5b7a7f504bbf3d228f443e3ca4d62b59aca84e990cacaf5c5"
            + "2b0930daa23de94ce87017ba2d84988ddfc9c58db67aada613c2dd08457941a6"
    )]
    public void Counter_mode_gives_the_published_blocks(string key, string expected)
    {
        var data = Vectors.Bytes(
            """
            6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e51
            30c81c46a35ce411e5fbc1191a0a52eff69f2445df4f9b17ad2b417be66c3710
            """
        );
        var counter = Vectors.Bytes("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff");
        using var aes = new AesCounter(Vectors.Bytes(key), counter);

        // The counter goes on from one call to the next.
        aes.Apply(data.AsSpan(0, 16));
        aes.Apply(data.AsSpan(16));

        Assert.Equal(Vectors.Bytes(expected), data);
        Assert.Throws<ArgumentException>(() => aes.Apply(new byte[17]));
    }

    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void Counter_mode_equals_bouncy_castle_over_every_carry(int keySize)
    {
        var key = RandomNumberGenerator.GetBytes(keySize);
        for (var ones = 0; ones <= 16; ones++)
        {
            byte[] counter = [.. new byte[16 - ones], .. Enumerable.Repeat((byte)0xFF, ones)];
            var data = RandomNumberGenerator.GetBytes(16 * 700);
            var other = new SicBlockCipher(new AesEngine());
            other.Init(true, new ParametersWithIV(new KeyParameter(key), counter));
            var expected = new byte[data.Length];
            for (var at = 0; at < data.Length; at += 16)
            {
                other.ProcessBlock(data, at, expected, at);
            }

            using var aes = new AesCounter(key, counter);
            aes.Apply(data);

            Assert.Equal(expected, data);
        }
    }

    [Fact]
    public void Aes_gcm_of_this_system_gives_the_published_results()
    {
        foreach (var test in Vectors.Load("aes_gcm_test"))
        {
            using var aes = new AesGcm(test.Hex("key"), 16);
            var plain = new byte[test.Hex("ct").Length];
            void Decrypt() =>
                aes.Decrypt(
                    test.Hex("iv"),
                    test.Hex("ct"),
                    test.Hex("tag"),
                    plain,
                    test.Hex("aad")
                );
            if (test.IsValid())
            {
                Decrypt();
                Assert.Equal(test.Hex("msg"), plain);
            }
            else
            {
                Assert.Throws<AuthenticationTagMismatchException>(Decrypt);
            }
        }
    }

    /// <summary>RFC 5647 has no vectors. The counter starts just below its end, so it wraps.</summary>
    [Theory]
    [InlineData(16)]
    [InlineData(32)]
    public void Gcm_packets_equal_bouncy_castle(int keySize)
    {
        var key = RandomNumberGenerator.GetBytes(keySize);
        byte[] fixedPart = [9, 8, 7, 0xFF];
        using var sender = new GcmCipher(key, [.. fixedPart, .. Counter(ulong.MaxValue - 2)]);
        using var receiver = new GcmCipher(key, [.. fixedPart, .. Counter(ulong.MaxValue - 2)]);
        for (var i = 0u; i < 6; i++)
        {
            var packet = Packet(16 * (1 + (int)i));
            var other = new GcmBlockCipher(new AesEngine());
            byte[] nonce = [.. fixedPart, .. Counter(unchecked(ulong.MaxValue - 2 + i))];
            other.Init(true, new AeadParameters(new KeyParameter(key), 128, nonce, packet[..4]));
            var expected = new byte[packet.Length - 4 + 16];
            var done = other.ProcessBytes(packet, 4, packet.Length - 4, expected, 0);
            other.DoFinal(expected, done);

            var sent = CipherCases.Protect(sender, i, packet, tagSize: 16);

            Assert.Equal([.. packet[..4], .. expected], sent);
            Assert.Equal(packet[5..^4], receiver.Receive(i, sent, out _));
        }

        static byte[] Counter(ulong value)
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
            return bytes;
        }
    }

    [Theory]
    [InlineData("hmac_sha1_test")]
    [InlineData("hmac_sha256_test")]
    [InlineData("hmac_sha512_test")]
    public void Hmac_of_this_system_gives_the_published_results(string file)
    {
        var hash =
            file.Contains("256", StringComparison.Ordinal) ? HashAlgorithmName.SHA256
            : file.Contains("512", StringComparison.Ordinal) ? HashAlgorithmName.SHA512
            : HashAlgorithmName.SHA1;
        foreach (var test in Vectors.Load(file))
        {
            using var mac = IncrementalHash.CreateHMAC(hash, test.Hex("key"));
            mac.AppendData(test.Hex("msg"));
            Assert.Equal(test.IsValid(), mac.GetHashAndReset().SequenceEqual(test.Hex("tag")));
        }
    }

    /// <summary>Both MAC forms, over several packets with a wrapping sequence number.</summary>
    [Theory]
    [InlineData(256, true)]
    [InlineData(256, false)]
    [InlineData(512, true)]
    [InlineData(512, false)]
    public void Counter_mode_packets_equal_bouncy_castle(int macBits, bool encryptThenMac)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var counter = RandomNumberGenerator.GetBytes(16);
        var macKey = RandomNumberGenerator.GetBytes(macBits / 8);
        var hash = macBits == 256 ? HashAlgorithmName.SHA256 : HashAlgorithmName.SHA512;
        using var sender = new CtrHmacCipher(key, counter, hash, macKey, encryptThenMac);
        using var receiver = new CtrHmacCipher(key, counter, hash, macKey, encryptThenMac);
        var stream = new SicBlockCipher(new AesEngine());
        stream.Init(true, new ParametersWithIV(new KeyParameter(key), counter));
        var mac = new HMac(macBits == 256 ? new Sha256Digest() : new Sha512Digest());
        mac.Init(new KeyParameter(macKey));

        for (var i = 0u; i < 6; i++)
        {
            var sequence = unchecked(uint.MaxValue - 2 + i);
            var start = encryptThenMac ? 4 : 0;
            var packet = Packet((16 * (2 + (int)i)) - 4 + start);
            var encrypted = packet.ToArray();
            for (var at = start; at < packet.Length; at += 16)
            {
                stream.ProcessBlock(packet, at, encrypted, at);
            }
            var number = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(number, sequence);
            mac.BlockUpdate(number);
            mac.BlockUpdate(encryptThenMac ? encrypted : packet);
            var tag = new byte[mac.GetMacSize()];
            mac.DoFinal(tag);

            var sent = CipherCases.Protect(sender, sequence, packet, tag.Length);

            Assert.Equal([.. encrypted, .. tag], sent);
            Assert.Equal(packet[5..^4], receiver.Receive(sequence, sent, out _));
        }
    }

    /// <summary>A plain packet with random contents and 4 bytes of padding.</summary>
    private static byte[] Packet(int length)
    {
        var packet = RandomNumberGenerator.GetBytes(4 + length);
        BinaryPrimitives.WriteInt32BigEndian(packet, length);
        packet[4] = 4;
        return packet;
    }
}
