using System.Buffers.Binary;
using Org.BouncyCastle.Math.EC.Rfc7748;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>
/// Real exchanges with OpenSSH, played again on every system. OpenSSH signed the hash, so a right
/// signature proves the shared secret, and it accepted our packets, so ours must come out the same.
/// </summary>
public sealed class RecordedExchangeTests
{
    public static TheoryData<string> Names => new(Recording.Files);

    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_same_numbers_open_the_hosts_packets(string name)
    {
        var recording = Recording.Load(name);
        using var stream = new Script(Convert.FromHexString(recording.Received), 100);
        await using var attempt = recording.Attempt(stream, OurVersion(recording));

        var result = await attempt.ExchangeAsync();

        Assert.Equal("ssh-userauth", await attempt.RequestServiceAsync());
        Assert.True(result.Algorithms.Strict);
        Assert.Contains("rsa-sha2-512", attempt.Extensions!.SignatureAlgorithms!);
        Assert.StartsWith("SSH-2.0-OpenSSH_", recording.Host, StringComparison.Ordinal);
    }

    /// <summary>
    /// Opens what we sent as the host did, and seals it again: with the same padding every byte must
    /// be the one that OpenSSH accepted.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task Our_packets_are_the_ones_the_host_accepted(string name)
    {
        var recording = Recording.Load(name);
        var (keys, shared) = await DeriveAsync(recording);
        using var _ = shared;
        var sent = Convert.FromHexString(recording.Sent);
        // The line, KEXINIT, our value and NEWKEYS.
        var packet = SkipPlain(sent, packets: 3);

        using var opener = Create();
        var opened = packet.ToArray();
        Range payload;
        while (!opener.Open(0, opened.AsSpan(0, opener.Needed), out payload)) { }

        Assert.Equal(
            [MessageType.ServiceRequest, .. Wired.Strings("ssh-userauth"u8.ToArray())],
            opened[payload]
        );
        var tag = CipherCases.TagSize($"{recording.Cipher} {recording.Mac}");
        BinaryPrimitives.WriteInt32BigEndian(opened, packet.Length - 4 - tag);
        using var sealer = Create();
        Assert.Equal(packet, CipherCases.Protect(sealer, 0, opened[..^tag], tag));

        PacketCipher Create() =>
            PacketCiphers.Create(recording.Cipher, recording.Mac, keys, toHost: true);
    }

    /// <summary>
    /// The nonce of ChaCha20-Poly1305 is the sequence number, so OpenSSH's second packet shows how it is
    /// written: it opens under number 1 only, and comes out the same.
    /// </summary>
    [Fact]
    public async Task The_second_chacha_packet_of_the_host_opens_under_its_number()
    {
        var recording = Recording.Load("ecdh-sha2-nistp384");
        Assert.StartsWith("chacha20", recording.Cipher, StringComparison.Ordinal);
        var (keys, shared) = await DeriveAsync(recording);
        using var owned = shared;
        using var cipher = PacketCiphers.Create(recording.Cipher, null, keys, toHost: false);
        // The line, KEXINIT, the reply and NEWKEYS.
        var received = SkipPlain(Convert.FromHexString(recording.Received), packets: 3);
        cipher.Receive(0, received, out var first);
        var packet = received[first..];
        using var wrong = PacketCiphers.Create(recording.Cipher, null, keys, toHost: false);
        Assert.Throws<ProtocolException>(() => wrong.Receive(0, packet, out _));

        var payload = cipher.Receive(1, packet, out var size);

        Assert.Equal(
            [MessageType.ServiceAccept, .. Wired.Strings("ssh-userauth"u8.ToArray())],
            payload
        );
        var opened = packet[..size];
        while (!cipher.Open(1, opened.AsSpan(0, cipher.Needed), out _)) { }
        BinaryPrimitives.WriteInt32BigEndian(opened, size - 4 - 16);
        Assert.Equal(packet[..size], CipherCases.Protect(cipher, 1, opened[..^16], 16));
    }

    /// <summary>
    /// Checks the recording, not our code: in the value that OpenSSH accepted, the post-quantum key
    /// comes first, then the one of X25519 (RFC 10042 Sec 2.1, RFC 9941 Sec 3). The replays compare
    /// what our code sends with it.
    /// </summary>
    [Theory]
    [InlineData("mlkem768x25519-sha256", 1_184)]
    [InlineData("sntrup761x25519-sha512", 1_158)]
    public void Our_hybrid_value_has_the_post_quantum_key_first(string name, int quantum)
    {
        var recording = Recording.Load(name);
        var parts = recording.Keys.Select(Convert.FromHexString).ToArray();
        // After the line and KEXINIT.
        var packet = SkipPlain(Convert.FromHexString(recording.Sent), packets: 1);
        var reader = new WireReader(packet.AsSpan(5));
        Assert.Equal(MessageType.ExchangeInit, reader.ReadByte());

        var value = reader.ReadString();

        Assert.Equal(quantum + 32, value.Length);
        var classical = new byte[32];
        X25519.ScalarMultBase(parts[^1], classical);
        Assert.Equal(classical, value[quantum..].ToArray());
        using var kem = parts.Length == 2 ? new MlKem768(parts[0]) : null;
        Assert.Equal(kem?.PublicKey ?? parts[0], value[..quantum].ToArray());
    }

    private static byte[] SkipPlain(byte[] stream, int packets)
    {
        var start = stream.AsSpan().IndexOf("\n"u8) + 1;
        for (var i = 0; i < packets; i++)
        {
            start += 4 + BinaryPrimitives.ReadInt32BigEndian(stream.AsSpan(start));
        }
        return stream[start..];
    }

    /// <summary>
    /// Everything before the new keys is under the signature or checked: no bit of it may change
    /// unnoticed.
    /// </summary>
    [Fact]
    public async Task No_changed_bit_before_the_new_keys_is_accepted()
    {
        var recording = Recording.Load("curve25519-sha256");
        var received = Convert.FromHexString(recording.Received);
        var end = received.AsSpan().IndexOf("\n"u8) + 1;
        for (var plain = 0; plain < 2; plain++)
        {
            end += 4 + BinaryPrimitives.ReadInt32BigEndian(received.AsSpan(end));
        }
        var accepted = new List<int>();
        for (var at = 0; at < end; at++)
        {
            var changed = received.ToArray();
            changed[at] ^= (byte)(1 << (at % 8));
            using var stream = new Script(changed);
            await using var attempt = recording.Attempt(stream, OurVersion(recording));
            try
            {
                await attempt.ExchangeAsync();
                accepted.Add(at);
            }
            catch (Exception e) when (e is ProtocolException or IOException)
            {
                // The expected end; SshException is an IOException.
            }
        }
        // The padding of KEXINIT and of the reply, which RFC 4253 leaves out of the hash.
        var padding = Padding(received);
        Assert.Equal(padding, accepted);
    }

    /// <summary>
    /// A damaged ciphertext of a post-quantum scheme gives another secret and no error, so the
    /// signature has to fail; the last byte belongs to the classical half.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task A_changed_public_value_is_not_accepted(string name)
    {
        var recording = Recording.Load(name);
        var received = Convert.FromHexString(recording.Received);
        var value = (await ReadReplyAsync(recording)).PublicValue;
        var start = received.AsSpan().IndexOf(value.Span);
        foreach (var at in new[] { 0, value.Length / 2, value.Length - 1 })
        {
            var changed = received.ToArray();
            changed[start + at] ^= 2;
            using var stream = new Script(changed);
            await using var attempt = recording.Attempt(stream, OurVersion(recording));
            await Assert.ThrowsAsync<ProtocolException>(attempt.ExchangeAsync);
        }
    }

    [Fact]
    public void Every_algorithm_offered_is_in_a_recording()
    {
        var all = Recording.Files.Select(Recording.Load).ToList();
        var offers = Offers.Create(allowWeak: true);

        Assert.Empty(offers.KeyExchanges.Except(all.Select(each => each.KeyExchange)));
        Assert.Empty(offers.HostKeys.Except(all.Select(each => each.HostKey)));
        Assert.Empty(offers.Ciphers.Except(all.Select(each => each.Cipher)));
        Assert.Empty(offers.Macs.Except(all.Select(each => each.Mac)));
        Assert.Contains(all, each => each.Host.Contains("OpenSSH_9."));
        Assert.Contains(all, each => each.Host.Contains("OpenSSH_10."));
    }

    private static byte[] OurVersion(Recording recording)
    {
        var sent = Convert.FromHexString(recording.Sent);
        return sent[..sent.AsSpan().IndexOf("\r\n"u8)];
    }

    /// <summary>The places of the padding in the first two packets.</summary>
    private static List<int> Padding(byte[] received)
    {
        var places = new List<int>();
        var start = received.AsSpan().IndexOf("\n"u8) + 1;
        for (var plain = 0; plain < 2; plain++)
        {
            var next = start + 4 + BinaryPrimitives.ReadInt32BigEndian(received.AsSpan(start));
            places.AddRange(Enumerable.Range(next - received[start + 4], received[start + 4]));
            start = next;
        }
        return places;
    }

    /// <summary>Derives the keys as <see cref="KeyExchange"/> does, which keeps them to itself.</summary>
    private static async Task<(KeyDerivation Keys, Secret Shared)> DeriveAsync(Recording recording)
    {
        using var stream = new Script(Convert.FromHexString(recording.Received));
        await using var attempt = recording.Attempt(stream, OurVersion(recording));
        var hash = (await attempt.ExchangeAsync()).SessionId;
        using var agreement = RecordedKeys.Restore(recording.KeyExchange, recording.Keys);
        var shared = agreement.Agree((await ReadReplyAsync(recording)).PublicValue.Span);
        return (agreement.DeriveKeys(shared, hash, hash), shared);
    }

    private static async Task<ExchangeReply> ReadReplyAsync(Recording recording)
    {
        var cancel = TestContext.Current.CancellationToken;
        using var stream = new Script(Convert.FromHexString(recording.Received));
        await Identification.ExchangeAsync(stream, new Fixture.TestLog(), cancel);
        using var reader = new PacketReader(stream);
        await reader.ReadAsync(cancel);
        return ExchangeReply.Parse((await reader.ReadAsync(cancel)).Span);
    }
}
