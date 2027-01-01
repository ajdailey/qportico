using System.Buffers.Binary;
using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>What every cipher does with good, damaged and dishonest packets.</summary>
public sealed class PacketCipherTests
{
    public static TheoryData<string> Ciphers => CipherCases.Data;

    public static TheoryData<string> OlderCiphers => new(CipherCases.Older);

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void Packets_of_every_size_come_back(string names)
    {
        using var sender = CipherCases.Create(names);
        using var receiver = CipherCases.Create(names);
        var sequence = uint.MaxValue - 5;
        foreach (var size in Enumerable.Range(1, 70).Concat([255, 4_096, 32_768, 65_000]))
        {
            var payload = RandomNumberGenerator.GetBytes(size);
            var sent = sender.Send(sequence, payload);

            Assert.Equal(payload, receiver.Receive(sequence, sent, out var read));
            Assert.Equal(sent.Length, read);
            unchecked
            {
                sequence++;
            }
        }
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void The_two_directions_have_other_keys(string names)
    {
        using var sender = CipherCases.Create(names, toHost: true);
        using var receiver = CipherCases.Create(names, toHost: false);

        Refused(receiver, 0, sender.Send(0, [1, 2, 3]));
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void A_packet_with_any_bit_changed_is_refused(string names)
    {
        using var sender = CipherCases.Create(names);
        var sent = sender.Send(3, [94, .. new byte[40]]);

        for (var bit = 0; bit < sent.Length * 8; bit++)
        {
            var changed = sent.ToArray();
            changed[bit / 8] ^= (byte)(1 << (bit % 8));
            using var receiver = CipherCases.Create(names);
            var failure = Assert.Throws<ProtocolException>(() =>
                receiver.Receive(3, changed, out _)
            );
            // The tag decides, and no check of the padding after it.
            Assert.True(bit < 32 || failure.Message.Contains("was changed"), failure.Message);
        }
        using var last = CipherCases.Create(names);
        last.Receive(3, sent, out _);
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void A_packet_out_of_order_is_refused(string names)
    {
        using var sender = CipherCases.Create(names);
        var first = sender.Send(0, [1]);
        var second = sender.Send(1, [2]);

        using var skips = CipherCases.Create(names);
        Refused(skips, 0, second);
        using var repeats = CipherCases.Create(names);
        repeats.Receive(0, first, out _);
        Refused(repeats, 1, first);
    }

    /// <summary>GCM counts packets by itself; the others take the number they are given.</summary>
    [Theory]
    [MemberData(nameof(Ciphers))]
    public void The_sequence_number_is_authentic(string names)
    {
        using var sender = CipherCases.Create(names);
        using var receiver = CipherCases.Create(names);
        var sent = sender.Send(0x01020304, [1]);

        if (names.Contains("gcm", StringComparison.Ordinal))
        {
            receiver.Receive(0, sent, out _);
        }
        else
        {
            Refused(receiver, 0x01020305, sent);
        }
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void Nothing_opens_after_a_failure(string names)
    {
        using var sender = CipherCases.Create(names);
        using var receiver = CipherCases.Create(names);
        var sent = sender.Send(0, [1, 2, 3]);
        Refused(receiver, 0, [.. sent[..^1], (byte)(sent[^1] ^ 1)]);

        // The good packet comes too late.
        var packet = new byte[receiver.Needed];
        sent.CopyTo(packet, 0);
        Assert.Throws<ProtocolException>(() => receiver.Open(0, packet, out _));
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void The_caller_must_give_the_bytes_that_are_needed(string names)
    {
        using var sender = CipherCases.Create(names);
        using var receiver = CipherCases.Create(names);
        var packet = new byte[receiver.Needed + 1];

        Assert.Throws<ArgumentException>(() => receiver.Open(0, packet, out _));
        // It is an error of ours, so the connection goes on.
        receiver.Receive(0, sender.Send(0, [1]), out _);
    }

    /// <summary>
    /// Lengths with a right tag. OpenSSH sends 8 with ChaCha20-Poly1305 for a payload of one byte.
    /// </summary>
    [Theory]
    [InlineData("aes256-gcm@openssh.com", 16, 0, 8, 12, 15, 17, 24)]
    [InlineData("chacha20-poly1305@openssh.com", 8, 0, 4, 5, 7, 9, 12)]
    [InlineData("aes256-ctr hmac-sha2-256-etm@openssh.com", 16, 0, 8, 12, 15, 17, 24)]
    [InlineData("aes128-ctr hmac-sha2-256", 12, 0, 8, 11, 13, 16, 24)]
    [InlineData("aes256-cbc hmac-sha1", 12, 0, 4, 8, 11, 13, 16, 20, 24)]
    [InlineData("aes256-cbc hmac-sha2-256-etm@openssh.com", 16, 0, 8, 12, 15, 17, 24)]
    [InlineData("3des-cbc hmac-sha1", 12, 0, 4, 8, 11, 13, 16, 24)]
    [InlineData("3des-cbc hmac-sha2-512-etm@openssh.com", 8, 0, 4, 5, 7, 9, 12, 20)]
    public void The_length_must_leave_room_and_fill_blocks(
        string names,
        int least,
        params int[] refused
    )
    {
        var tag = CipherCases.TagSize(names);
        uint[] large = [65_537, 65_540, 65_544, 65_552, 0x7FFF_FFF0, 0xFFFF_FFF0, 0xFFFF_FFFF];
        foreach (var length in refused.Select(length => (uint)length).Concat(large))
        {
            using var receiver = CipherCases.Create(names);
            var read = Refused(receiver, 0, Claim(names, length));
            // The older form reads on; the others stop at the length.
            var expected = CipherCases.Older.Contains(names) ? 65_536 + tag : 4;
            Assert.Equal(expected, read);
        }
        using var sender = CipherCases.Create(names);
        using var good = CipherCases.Create(names);
        var packet = new byte[4 + least];
        BinaryPrimitives.WriteInt32BigEndian(packet, least);
        packet[4] = 4;
        var payload = good.Receive(0, CipherCases.Protect(sender, 0, packet, tag), out _);
        Assert.Equal(least - 5, payload.Length);
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void The_padding_has_four_bytes_and_leaves_one(string names)
    {
        const int length = 16;
        var apart = !CipherCases.Older.Contains(names);
        var size = apart ? length : length + 12;
        foreach (var padding in new[] { 0, 3, size - 1, size, 255 })
        {
            Assert.Throws<ProtocolException>(() => SendPadded(padding));
        }
        Assert.Equal(size - 5, SendPadded(4).Length);
        Assert.Single(SendPadded(size - 2));

        byte[] SendPadded(int padding)
        {
            using var sender = CipherCases.Create(names);
            using var receiver = CipherCases.Create(names);
            var packet = new byte[4 + size];
            BinaryPrimitives.WriteInt32BigEndian(packet, size);
            packet[4] = (byte)padding;
            var sent = CipherCases.Protect(sender, 0, packet, CipherCases.TagSize(names));
            return receiver.Receive(0, sent, out _);
        }
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public void Padding_is_random_and_hides_the_length_when_asked(string names)
    {
        using var cipher = CipherCases.Create(names);
        var sizes = Enumerable
            .Range(1, 400)
            .Select(size => cipher.Send(0, new byte[size], PacketCipher.LargestMultiple).Length)
            .Distinct();
        Assert.InRange(sizes.Count(), 2, 3);

        using var sender = CipherCases.Create(names);
        using var receiver = CipherCases.Create(names);
        var buffer = sender.Send(0, [1], PacketCipher.LargestMultiple);
        if (!receiver.Open(0, buffer.AsSpan(0, receiver.Needed), out _))
        {
            Assert.True(receiver.Open(0, buffer, out _));
        }
        // 200 random bytes have more than 60 values, except once in far more runs than ever happen.
        Assert.True(buffer[10..210].Distinct().Count() > 60);

        buffer = new byte[PacketCipher.BufferSize];
        var total = cipher.Seal(0, buffer, 1);
        // RFC 4253 Sec 6: 16 bytes or more without the tag.
        Assert.True(total - CipherCases.TagSize(names) >= 16);
        Assert.Throws<ArgumentException>(() => cipher.Seal(0, buffer, 1, 12));
        Assert.Throws<ArgumentOutOfRangeException>(() => cipher.Seal(0, buffer, 1, 256));
        Assert.Throws<ArgumentOutOfRangeException>(() => cipher.Seal(0, buffer, 0));
        Assert.Throws<ArgumentException>(() => cipher.Seal(0, buffer, WireLimits.Packet));
    }

    /// <summary>
    /// The end of a connection must not show what a changed packet decrypted to. Each byte is
    /// changed alone, so every check fails at least once: length too small, too large, not whole
    /// blocks, another length that is allowed, the text, the padding and the tag.
    /// </summary>
    [Theory]
    [MemberData(nameof(OlderCiphers))]
    public void Every_damage_ends_alike_with_a_plain_mac(string names)
    {
        var tag = CipherCases.TagSize(names);
        using var sender = CipherCases.Create(names);
        var sent = sender.Send(9, new byte[300]);
        var texts = new HashSet<string>();
        for (var at = 0; at < sent.Length; at++)
        {
            foreach (var change in new byte[] { 1, 0x10, 0x80, 0xFF })
            {
                var changed = sent.ToArray();
                changed[at] ^= change;
                using var receiver = CipherCases.Create(names);
                var read = 0;
                var failure = Assert.Throws<ProtocolException>(() =>
                    receiver.Receive(9, changed, out read)
                );
                Assert.Equal(65_536 + tag, read);
                Assert.Null(failure.InnerException);
                texts.Add(failure.Message);
            }
        }
        // The largest packet, with a wrong tag, has nothing left to read.
        using var other = CipherCases.Create(names);
        var largest = other.Send(0, new byte[65_536 - 5 - 4]);
        Assert.Equal(65_536 + tag, largest.Length);
        largest[^1] ^= 1;
        using var last = CipherCases.Create(names);
        var end = 0;
        var same = Assert.Throws<ProtocolException>(() => last.Receive(0, largest, out end));
        Assert.Equal(65_536 + tag, end);
        texts.Add(same.Message);
        Assert.Single(texts);
    }

    /// <summary>
    /// The work after damage must not depend on the length the packet claimed: the rest of the
    /// largest packet is decrypted too.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void The_rest_after_damage_is_handled_like_a_packet(int at)
    {
        const string names = "aes256-ctr hmac-sha2-256";
        using var sender = CipherCases.Create(names);
        using var receiver = CipherCases.Create(names);
        var buffer = new byte[PacketCipher.BufferSize];
        sender.Send(0, new byte[40]).CopyTo(buffer, 0);
        buffer[at] ^= 0x80;

        Assert.Throws<ProtocolException>(() =>
        {
            while (!receiver.Open(0, buffer.AsSpan(0, receiver.Needed), out _)) { }
        });

        // The zeros that followed the packet have become the key stream, up to the tag.
        Assert.True(buffer[200..65_536].Chunk(1_024).All(part => part.Distinct().Count() > 100));
    }

    /// <summary>
    /// A length in the clear helps to find a fault. ChaCha20-Poly1305 decrypts it, and nothing decrypted
    /// may leave before the tag is right.
    /// </summary>
    [Theory]
    [InlineData("aes256-gcm@openssh.com", true)]
    [InlineData("aes256-ctr hmac-sha2-256-etm@openssh.com", true)]
    [InlineData("chacha20-poly1305@openssh.com", false)]
    public void Only_a_length_in_the_clear_is_named(string names, bool named)
    {
        const uint length = 1_234_567;
        var sent = Claim(names, length);
        using var receiver = CipherCases.Create(names);

        var failure = Assert.Throws<ProtocolException>(() => receiver.Receive(0, sent, out _));

        Assert.Contains("length", failure.Message);
        Assert.Equal(named, failure.Message.Any(char.IsAsciiDigit));
    }

    [Fact]
    public void Names_that_are_not_offered_are_errors_of_the_caller()
    {
        Assert.Throws<ArgumentException>(() => CipherCases.Create("none"));
        Assert.Throws<ArgumentException>(() => CipherCases.Create("aes192-cbc hmac-sha2-256"));
        Assert.Throws<ArgumentException>(() => CipherCases.Create("aes256-cbc"));
        Assert.Throws<ArgumentException>(() => CipherCases.Create("3des-cbc none"));
        Assert.Throws<ArgumentException>(() => CipherCases.Create("aes256-ctr"));
        Assert.Throws<ArgumentException>(() => CipherCases.Create("aes256-ctr none"));
        Assert.Throws<ArgumentException>(() => CipherCases.Create("aes256-ctr hmac-sha1-96"));
        Assert.All(CipherCases.All, names =>
            Assert.Equal(!names.Contains(' '), PacketCiphers.HasOwnTag(names.Split(' ')[0]))
        );
    }

    /// <summary>A packet that claims a length, with a right tag as far as there can be one.</summary>
    private static byte[] Claim(string names, uint length)
    {
        using var sender = CipherCases.Create(names);
        // The older form encrypts whole blocks from the first byte.
        var size = length > 100 ? 64 : Math.Max(16, 4 + (int)length);
        size =
            names.Contains("chacha", StringComparison.Ordinal) ? size
            : CipherCases.Older.Contains(names) ? (size + 15) / 16 * 16
            : 4 + ((size + 11) / 16 * 16);
        var packet = new byte[size];
        BinaryPrimitives.WriteUInt32BigEndian(packet, length);
        packet[4] = 4;
        return CipherCases.Protect(sender, 0, packet, CipherCases.TagSize(names));
    }

    private static int Refused(PacketCipher cipher, uint sequence, byte[] packet)
    {
        var read = 0;
        Assert.Throws<ProtocolException>(() => cipher.Receive(sequence, packet, out read));
        return read;
    }
}
