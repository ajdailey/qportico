using System.Buffers.Binary;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>CBC against published answers, and what damage to a packet with a plain MAC shows.</summary>
public sealed class CbcCipherTests
{
    /// <summary>NIST SP 800-38A Sec F.2.1, F.2.2, F.2.5 and F.2.6.</summary>
    [Theory]
    [InlineData(
        "aes128-cbc",
        "2b7e151628aed2a6abf7158809cf4f3c",
        "7649abac8119b246cee98e9b12e9197d5086cb9b507219ee95db113a917678b2"
            + "73bed6b8e3c1743b7116e69e222295163ff1caa1681fac09120eca307586e1a7"
    )]
    [InlineData(
        "aes256-cbc",
        "603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4",
        "f58c4c04d6e5f1ba779eabfb5f7bfbd69cfc4e967edb808d679f777bc6702c7d"
            + "39f23369a9d9bacfa530e26304231461b2eb05e2c39be9fcda6c19078c6a9d1b"
    )]
    public void Blocks_are_the_published_ones(string name, string key, string expected)
    {
        var plain = Vectors.Bytes(
            """
            6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e51
            30c81c46a35ce411e5fbc1191a0a52eff69f2445df4f9b17ad2b417be66c3710
            """
        );
        using var cipher = CipherCases.CreateChained(
            name,
            Vectors.Bytes(key),
            Vectors.Bytes("000102030405060708090a0b0c0d0e0f"),
            HashAlgorithmName.SHA256,
            new byte[32],
            encryptThenMac: false
        );

        // The second packet starts with the last block of the first.
        var first = CipherCases.Protect(cipher, 0, plain[..16], tagSize: 32);
        var second = CipherCases.Protect(cipher, 1, plain[16..], tagSize: 32);

        byte[] both = [.. first[..16], .. second[..48]];
        Assert.Equal(Vectors.Bytes(expected), both);
    }

    /// <summary>Several packets, whose vectors and sequence numbers go on.</summary>
    [Theory]
    [InlineData("aes256-cbc", 32, false)]
    [InlineData("aes256-cbc", 32, true)]
    [InlineData("aes128-cbc", 16, false)]
    [InlineData("3des-cbc", 24, false)]
    [InlineData("3des-cbc", 24, true)]
    public void Packets_equal_bouncy_castle(string name, int keySize, bool encryptThenMac)
    {
        var block = CipherCases.BlockSize(name);
        var key = RandomNumberGenerator.GetBytes(keySize);
        var vector = RandomNumberGenerator.GetBytes(block);
        var macKey = RandomNumberGenerator.GetBytes(20);
        using var sender = Create();
        using var receiver = Create();
        var other = new CbcBlockCipher(block == 8 ? new DesEdeEngine() : new AesEngine());
        ICipherParameters keyParameter =
            block == 8 ? new DesEdeParameters(key) : new KeyParameter(key);
        other.Init(true, new ParametersWithIV(keyParameter, vector));
        var mac = new HMac(new Sha1Digest());
        mac.Init(new KeyParameter(macKey));

        for (var i = 0u; i < 6; i++)
        {
            var sequence = unchecked(uint.MaxValue - 2 + i);
            var start = encryptThenMac ? 4 : 0;
            var packet = RandomNumberGenerator.GetBytes(start + (block * (2 + (int)i)));
            BinaryPrimitives.WriteInt32BigEndian(packet, packet.Length - 4);
            packet[4] = 4;
            var encrypted = packet.ToArray();
            for (var at = start; at < packet.Length; at += block)
            {
                other.ProcessBlock(packet, at, encrypted, at);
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

        CbcHmacCipher Create() =>
            CipherCases.CreateChained(
                name,
                key,
                vector,
                HashAlgorithmName.SHA1,
                macKey,
                encryptThenMac
            );
    }

    /// <summary>
    /// A packet whose length is not allowed takes the steps of one whose length is: the same count of
    /// calls, each over a size that an allowed length can ask for too. The time after the last byte
    /// depends on that size, so it must not tell that there was none.
    /// </summary>
    [Theory]
    [InlineData(8, 16)]
    [InlineData(16, 16)]
    public void A_length_that_is_not_allowed_takes_the_steps_of_one_that_is(int block, int least)
    {
        const int largest = 64;
        var allowed = Enumerable
            .Range(1, largest / block)
            .Select(blocks => blocks * block)
            .Where(size => size >= least)
            .ToList();
        foreach (var size in allowed)
        {
            Assert.Equal(Steps(block, size, largest), Damage(block, largest, (uint)size - 4).Steps);
        }

        foreach (var length in new uint[] { 0, 4, 13, largest + 12, 0x7FFF_FFFC, uint.MaxValue })
        {
            var seen = new HashSet<int>();
            // A size is missing from 300 with a chance under 1 in 10^15.
            for (var i = 0; i < 300; i++)
            {
                var (steps, size) = Damage(block, largest, length);
                Assert.Equal(Steps(block, size, largest), steps);
                seen.Add(size);
            }
            Assert.Equal(allowed, seen.Order());
        }
    }

    /// <summary>The same with the largest packet of the program.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void The_steps_are_the_same_with_the_largest_packet_of_the_program(int block)
    {
        foreach (var length in new uint[] { 0, 13, WireLimits.Packet + 12, uint.MaxValue })
        {
            for (var i = 0; i < 25; i++)
            {
                var (steps, size) = Damage(block, WireLimits.Packet, length);
                Assert.Equal(Steps(block, size, WireLimits.Packet), steps);
                Assert.Equal(steps, Damage(block, WireLimits.Packet, (uint)size - 4).Steps);
            }
        }
    }

    /// <summary>The sizes the ciphers of the program ask for in place of such a length.</summary>
    [Theory]
    [InlineData("aes256-cbc hmac-sha2-256")]
    [InlineData("3des-cbc hmac-sha1")]
    [InlineData("aes256-ctr hmac-sha2-256")]
    public void A_replaced_length_asks_for_any_size_a_packet_can_have(string names)
    {
        var block = CipherCases.BlockSize(names);
        var tag = CipherCases.TagSize(names);
        using var sender = CipherCases.Create(names);
        var packet = new byte[64];
        BinaryPrimitives.WriteUInt32BigEndian(packet, WireLimits.Packet + 12);
        var sent = CipherCases.Protect(sender, 0, packet, tag);
        var sizes = new List<int>();
        for (var i = 0; i < 200; i++)
        {
            using var receiver = CipherCases.Create(names);
            receiver.Open(0, sent.AsSpan(0, receiver.Needed).ToArray(), out _);
            sizes.Add(receiver.Needed - tag);
        }

        Assert.All(sizes, size => Assert.InRange(size, 16, WireLimits.Packet));
        Assert.All(sizes, size => Assert.Equal(0, size % block));
        // Each quarter is empty with a chance of 1 in 10^24.
        Assert.Equal(
            4,
            sizes.Select(size => (size - 1) / (WireLimits.Packet / 4)).Distinct().Count()
        );
    }

    /// <summary>
    /// The smallest and the largest size that is drawn, exactly. Each size is missed with a chance of
    /// 1 in 10^12.
    /// </summary>
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void A_replaced_length_asks_for_the_smallest_and_the_largest_packet_too(int block)
    {
        var packet = new byte[block];
        var steps = new List<string>();
        var (smallest, largest) = (int.MaxValue, 0);
        for (var i = 0; i < 28 * (WireLimits.Packet / block); i++)
        {
            steps.Clear();
            using var cipher = new OpenCipher(block, WireLimits.Packet, steps);
            cipher.Open(0, packet, out _);
            var size = cipher.Needed - OpenCipher.TagBytes;
            smallest = Math.Min(smallest, size);
            largest = Math.Max(largest, size);
        }

        Assert.Equal(16, smallest);
        Assert.Equal(WireLimits.Packet, largest);
    }

    /// <summary>With part of a block the last read would come before the end of the largest one.</summary>
    [Theory]
    [InlineData(16, 1_005)]
    [InlineData(8, 501)]
    public void The_largest_packet_has_whole_blocks(int block, int largest) =>
        Assert.Throws<ArgumentException>(() => new OpenCipher(block, largest, []).Dispose());

    /// <summary>What is read to, and what is decrypted and authenticated there.</summary>
    private static string Steps(int block, int size, int largest) =>
        size == largest
            ? $"read {block}, decrypt {block}, read {size}, decrypt {size - block}, MAC {size}"
            : $"read {block}, decrypt {block}, read {size}, decrypt {size - block}, MAC {size}, "
                + $"read {largest}, decrypt {largest - size}, MAC {largest - size}";

    /// <summary>Opens a packet with a wrong tag that claims a length.</summary>
    /// <returns>The steps, and the size asked for after the first block.</returns>
    private static (string Steps, int Size) Damage(int block, int largest, uint length)
    {
        var steps = new List<string>();
        using var cipher = new OpenCipher(block, largest, steps);
        var packet = new byte[largest + OpenCipher.TagBytes];
        BinaryPrimitives.WriteUInt32BigEndian(packet, length);
        var sizes = new List<int>();
        var failure = Assert.Throws<ProtocolException>(Open);
        Assert.Contains("was changed", failure.Message);
        return (string.Join(", ", steps), sizes[1]);

        void Open()
        {
            while (true)
            {
                var needed = cipher.Needed;
                sizes.Add(needed - (sizes.Count == 0 ? 0 : OpenCipher.TagBytes));
                steps.Add($"read {sizes[^1]}");
                cipher.Open(0, packet.AsSpan(0, needed), out _);
            }
        }
    }

    /// <summary>
    /// The length is refused although the tag is right for the size it was replaced by, here the only
    /// one there is.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(28)]
    [InlineData(uint.MaxValue)]
    public void A_right_tag_does_not_help_a_length_that_is_not_allowed(uint length)
    {
        using var sender = new OpenCipher(16, largest: 16, []);
        using var receiver = new OpenCipher(16, largest: 16, []);
        var packet = new byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(packet, length);
        packet[4] = 4;
        var sent = CipherCases.Protect(sender, 0, packet, OpenCipher.TagBytes);

        Assert.Throws<ProtocolException>(() => receiver.Receive(0, sent, out _));

        BinaryPrimitives.WriteUInt32BigEndian(packet, 12);
        using var good = new OpenCipher(16, largest: 16, []);
        good.Receive(0, CipherCases.Protect(sender, 0, packet, OpenCipher.TagBytes), out _);
    }

    [Fact]
    public void The_key_is_gone_with_the_cipher()
    {
        using var aes = Aes.Create();
        var key = Enumerable.Repeat((byte)7, 32).ToArray();
        aes.Key = key;
        var cipher = new CbcHmacCipher(
            aes,
            new byte[16],
            HashAlgorithmName.SHA256,
            new byte[32],
            encryptThenMac: false,
            largest: 64
        );
        Assert.Equal(key, aes.Key);

        cipher.Dispose();

        // The system's object clears its key, and makes a new one when asked for it.
        Assert.NotEqual(key, aes.Key);
    }

    /// <summary>Encrypts nothing, and notes what it is asked to decrypt and to authenticate.</summary>
    private sealed class OpenCipher(int block, int largest, List<string> steps)
        : HmacCipher(block, HashAlgorithmName.SHA256, new byte[32], encryptThenMac: false, largest)
    {
        internal const int TagBytes = 32;

        protected override void Encrypt(Span<byte> blocks) { }

        protected override void Decrypt(Span<byte> blocks) => steps.Add($"decrypt {blocks.Length}");

        private protected override void ComputeTag(
            uint sequence,
            ReadOnlySpan<byte> packet,
            Span<byte> tag
        )
        {
            steps.Add($"MAC {packet.Length}");
            base.ComputeTag(sequence, packet, tag);
        }
    }
}
