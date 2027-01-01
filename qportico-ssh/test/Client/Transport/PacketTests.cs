using System.Buffers.Binary;
using System.Security.Cryptography;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>What <see cref="PacketReader"/> and <see cref="PacketSender"/> add to the ciphers.</summary>
public sealed class PacketTests
{
    public static TheoryData<string> Ciphers => CipherCases.Data;

    /// <summary>
    /// The new keys start in the middle of what one read returns, and with the packet after the
    /// switch.
    /// </summary>
    [Theory]
    [MemberData(nameof(Ciphers))]
    public async Task Packets_come_back_however_they_are_cut_and_across_new_keys(string names)
    {
        foreach (var strict in new[] { false, true })
        {
            foreach (var chunk in new[] { 1, 7, int.MaxValue })
            {
                using var target = new MemoryStream();
#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
                using var sender = new PacketSender(target);
#pragma warning restore CA2000
                var sizes = chunk == 1 ? new[] { 1, 40 } : [1, 40, 32_768, 200, 65_000, 3];
                var sent = new List<byte[]>();
                foreach (var plain in new[] { true, false })
                {
                    if (!plain)
                    {
                        Switch(sender.SwitchTo, () => CipherCases.Create(names), strict);
                    }
                    foreach (var size in sizes)
                    {
                        sent.Add(RandomNumberGenerator.GetBytes(size));
                        await SendAsync(sender, sent[^1]);
                    }
                }

                using var stream = new Script(target.ToArray(), chunk);
                using var reader = new PacketReader(stream);
                for (var i = 0; i < sent.Count; i++)
                {
                    if (i == sizes.Length)
                    {
                        Switch(reader.SwitchTo, () => CipherCases.Create(names), strict);
                    }
                    Assert.Equal(sent[i], await ReadAsync(reader));
                }
                await Assert.ThrowsAsync<EndOfStreamException>(() => ReadAsync(reader));
            }
        }
    }

    /// <summary>GCM counts by itself, so only the others show the number.</summary>
    [Fact]
    public async Task Numbers_start_again_only_with_a_strict_exchange()
    {
        const string names = "chacha20-poly1305@openssh.com";
        foreach (var strict in new[] { false, true })
        {
            using var target = new MemoryStream();
#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
            using var sender = new PacketSender(target);
#pragma warning restore CA2000
            await SendAsync(sender, [1]);
            await SendAsync(sender, [2]);
            var plain = (int)target.Length;
            Switch(sender.SwitchTo, () => CipherCases.Create(names), strict);
            await SendAsync(sender, [3]);

#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
            using var cipher = CipherCases.Create(names);
#pragma warning restore CA2000
            var number = strict ? 0u : 2u;
            var bytes = target.ToArray().AsSpan(plain);
            Assert.Equal([3], cipher.Receive(number, bytes, out _));

            // And the reader expects the same.
            using var stream = new Script(target.ToArray());
#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
            using var reader = new PacketReader(stream);
#pragma warning restore CA2000
            await ReadAsync(reader);
            await ReadAsync(reader);
            Switch(reader.SwitchTo, () => CipherCases.Create(names), !strict);
            await Assert.ThrowsAsync<ProtocolException>(() => ReadAsync(reader));
        }
    }

    [Fact]
    public async Task One_key_protects_a_limited_number_of_packets_in_each_direction()
    {
        using var target = new MemoryStream();
        using var sender = new PacketSender(target, mostPackets: 3);
        for (var round = 0; round < 2; round++)
        {
            for (var i = 0; i < 3; i++)
            {
                await SendAsync(sender, [1]);
            }
            if (round == 0)
            {
                Switch(sender.SwitchTo, () => new PlainCipher(), false);
            }
        }
        var length = target.Length;
        await Assert.ThrowsAsync<ProtocolException>(() => SendAsync(sender, [1]));
        Assert.Equal(length, target.Length);

        using var stream = new Script(target.ToArray());
        using var reader = new PacketReader(stream, mostPackets: 3);
        for (var i = 0; i < 3; i++)
        {
            await ReadAsync(reader);
        }
        await Assert.ThrowsAsync<ProtocolException>(() => ReadAsync(reader));
    }

    /// <summary>The number of a packet has 32 bits, so one key ends before it comes back.</summary>
    [Fact]
    public void The_limit_without_a_test_is_below_the_numbers_there_are()
    {
        foreach (var type in new[] { typeof(PacketReader), typeof(PacketSender) })
        {
            var most = type.GetConstructors(
                    System.Reflection.BindingFlags.Instance
                        | System.Reflection.BindingFlags.NonPublic
                        | System.Reflection.BindingFlags.Public
                )
                .Single()
                .GetParameters()
                .Single(parameter => parameter.Name == "mostPackets");
            Assert.Equal(uint.MaxValue, most.DefaultValue);
        }
    }

    [Theory]
    [MemberData(nameof(Ciphers))]
    public async Task Nothing_is_read_after_a_damaged_packet(string names)
    {
        using var target = new MemoryStream();
        using var sender = new PacketSender(target);
        Switch(sender.SwitchTo, () => CipherCases.Create(names), true);
        await SendAsync(sender, new byte[100]);
        var bytes = target.ToArray();
        bytes[50] ^= 1;

        using var stream = new Script([.. bytes, .. new byte[70_000]]);
        using var reader = new PacketReader(stream);
        Switch(reader.SwitchTo, () => CipherCases.Create(names), true);
        await Assert.ThrowsAsync<ProtocolException>(() => ReadAsync(reader));
        await Assert.ThrowsAsync<IOException>(() => ReadAsync(reader));
    }

    [Fact]
    public async Task New_keys_do_not_revive_an_ended_direction()
    {
        using var stream = new Script([]);
        using var reader = new PacketReader(stream);
        using var sender = new PacketSender(stream);
        await Assert.ThrowsAsync<EndOfStreamException>(() => ReadAsync(reader));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SendWithAsync(sender, [1], new CancellationToken(canceled: true))
        );

        Assert.Throws<IOException>(() => Switch(reader.SwitchTo, () => new PlainCipher(), true));
        Assert.Throws<IOException>(() => Switch(sender.SwitchTo, () => new PlainCipher(), true));

        await Assert.ThrowsAsync<IOException>(() => ReadAsync(reader));
        await Assert.ThrowsAsync<IOException>(() => SendAsync(sender, [1]));
    }

    /// <summary>It can hold what a program printed.</summary>
    [Fact]
    public async Task The_readers_buffer_is_cleared()
    {
        // The largest packet, which reaches nearly to the end of the buffer.
        var sent = new byte[WireLimits.Packet];
        sent.AsSpan().Fill(7);
        BinaryPrimitives.WriteUInt32BigEndian(sent, WireLimits.Packet - 4);
        sent[4] = 4;
        using var stream = new Script(sent);
        Secret? buffer = null;
        Secret.Made = secret => buffer ??= secret;
        PacketReader reader;
        try
        {
            reader = new PacketReader(stream);
        }
        finally
        {
            Secret.Made = null;
        }
        // Pinned, so the garbage collector leaves no copy of it behind.
        var bytes = buffer!.Array;
        var payload = await reader.ReadAsync(CancellationToken.None);
        Assert.Equal(sent[5..^4], payload.ToArray());
        Assert.InRange(bytes.AsSpan().LastIndexOf((byte)7), bytes.Length - 256, bytes.Length - 1);

        reader.Dispose();

        Assert.DoesNotContain(bytes, value => value != 0);
    }

    [Fact]
    public async Task What_a_host_sends_before_the_login_is_bounded()
    {
        var small = new byte[16];
        small[3] = 12;
        small[4] = 4;
        var many = Enumerable.Repeat(small, PacketReader.MostLoginPackets + 1);
        Assert.Equal(PacketReader.MostLoginPackets, await CountAsync(many, loggedIn: false));
        Assert.Equal(PacketReader.MostLoginPackets + 1, await CountAsync(many, loggedIn: true));

        var large = new byte[65_536];
        large[2] = 0xFF;
        large[3] = 0xFC;
        large[4] = 4;
        var few = Enumerable.Repeat(large, 65);
        Assert.Equal(64, await CountAsync(few, loggedIn: false));
        Assert.Equal(65, await CountAsync(few, loggedIn: true));

        static async Task<int> CountAsync(IEnumerable<byte[]> packets, bool loggedIn)
        {
            using var stream = new Script([.. packets.SelectMany(packet => packet)]);
            using var reader = new PacketReader(stream) { LoggedIn = loggedIn };
            for (var count = 0; ; count++)
            {
                try
                {
                    await reader.ReadAsync(CancellationToken.None);
                }
                catch (Exception e) when (e is ProtocolException or EndOfStreamException)
                {
                    Assert.Equal(loggedIn, e is EndOfStreamException);
                    return count;
                }
            }
        }
    }

    /// <summary>Part of the packet can be on its way, and the next one would follow it.</summary>
    [Fact]
    public async Task Nothing_is_sent_after_a_send_that_failed_or_was_canceled()
    {
        var (near, far) = DuplexStream.Create();
        await using var _ = near;
        await using var __ = far;
        using var sender = new PacketSender(near);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SendWithAsync(sender, [1], new CancellationToken(canceled: true))
        );

        await Assert.ThrowsAsync<IOException>(() => SendAsync(sender, [1]));

        await near.DisposeAsync();
        var rest = await far.ReadAsync(new byte[1], TestContext.Current.CancellationToken);
        Assert.Equal(0, rest);
    }

    /// <summary>A password must not stay in the buffer, sent or not.</summary>
    [Fact]
    public async Task The_senders_buffer_is_cleared()
    {
        Secret? buffer = null;
        Secret.Made = secret => buffer ??= secret;
        PacketSender sender;
        try
        {
            sender = new PacketSender(Stream.Null);
        }
        finally
        {
            Secret.Made = null;
        }
        Switch(sender.SwitchTo, () => CipherCases.Create(CipherCases.All[0]), true);
        var bytes = buffer!.Array;
        var text = "mock-password"u8.ToArray();
        await SendAsync(sender, text);
        Assert.Equal(-1, bytes.AsSpan().IndexOf(text));
        var unsent = sender.Start();
        unsent.Bytes(text);
        Assert.NotEqual(-1, bytes.AsSpan().IndexOf(text));

        sender.Dispose();

        Assert.DoesNotContain(bytes, value => value != 0);
    }

    [Fact]
    public async Task The_longest_message_has_room_for_every_padding()
    {
        foreach (var names in CipherCases.All)
        {
#pragma warning disable CA2000 // Disposed by its using; the analysis loses it in the loop.
            using var sender = new PacketSender(Stream.Null);
#pragma warning restore CA2000
            Switch(sender.SwitchTo, () => CipherCases.Create(names), true);
            for (var less = 0; less < 300; less++)
            {
                var length = PacketSender.LongestPayload - less;
                await sender.SendAsync(length, 240, CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// The stream's reads ignore a cancel, as those of a program's output do. The read that the
    /// watch left behind must reach the next call, whatever has arrived meanwhile.
    /// </summary>
    [Fact]
    public async Task A_watch_loses_nothing_and_ends_with_the_connection()
    {
        using var target = new MemoryStream();
        using var writer = new PacketSender(target);
        for (byte i = 1; i <= 3; i++)
        {
            await SendAsync(writer, [i]);
        }
        var bytes = target.ToArray();
        var (near, far) = DuplexStream.Create();
        await using var _ = near;
        await using var __ = far;
        using var reader = new PacketReader(near);
        // Two packets and a part of the third.
        await far.WriteAsync(bytes.AsMemory(0, 36), CancellationToken.None);
        Assert.Equal([1], await ReadAsync(reader));

        await WatchAsync();
        // From the buffer, so the read of the watch goes on waiting, with a gap in front of it.
        Assert.Equal([2], await ReadAsync(reader));
        await WatchAsync();
#pragma warning disable CA2025 // The test awaits it, and a failed test only ends it with an error.
        var reading = ReadAsync(reader);
#pragma warning restore CA2025
        Assert.False(reading.IsCompleted);
        await far.WriteAsync(bytes.AsMemory(36), CancellationToken.None);
        Assert.Equal([3], await reading.Bounded());

        var last = reader.WatchAsync(CancellationToken.None);
        await far.DisposeAsync();
        await Assert.ThrowsAsync<EndOfStreamException>(() => last.Bounded());

        async Task WatchAsync()
        {
            using var stop = new CancellationTokenSource();
            var watching = reader.WatchAsync(stop.Token);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watching.Bounded());
        }
    }

    /// <summary>A host that goes on sending during a question fills one buffer and no more.</summary>
    [Fact]
    public async Task A_watch_takes_one_buffer_at_most()
    {
        using var stream = new Script(new byte[1_000_000], 1_000);
        using var reader = new PacketReader(stream);
        using var stop = new CancellationTokenSource();

        var watching = reader.WatchAsync(stop.Token);

        Assert.Equal(PacketCipher.BufferSize, stream.Position);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watching.Bounded());
    }

    /// <summary>Before the first keys nothing is authentic, so only these checks protect the reader.</summary>
    [Theory]
    [InlineData(0u, 4)]
    [InlineData(4u, 4)]
    [InlineData(11u, 4)]
    [InlineData(13u, 4)]
    [InlineData(65_537u, 4)]
    [InlineData(65_540u, 4)]
    [InlineData(0x7FFF_FFFCu, 4)]
    [InlineData(0xFFFF_FFFCu, 4)]
    [InlineData(0xFFFF_FFFFu, 4)]
    [InlineData(12u, 0)]
    [InlineData(12u, 3)]
    [InlineData(12u, 11)]
    [InlineData(12u, 255)]
    public async Task A_plain_packet_that_breaks_a_rule_is_refused(uint length, byte padding)
    {
        var bytes = new byte[100_000];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, length);
        bytes[4] = padding;
        using var stream = new Script(bytes, chunk: 1);
        using var reader = new PacketReader(stream);

        await Assert.ThrowsAsync<ProtocolException>(() => ReadAsync(reader));

        // A wrong length costs one block, and a wrong padding one packet.
        Assert.Equal(length == 12 ? 16 : 8, stream.Position);
    }

    /// <summary>Random damage in the stream: only the named failures, and the reader ends.</summary>
    [Theory]
    [MemberData(nameof(Ciphers))]
    public async Task A_damaged_stream_gives_only_the_named_failures(string names)
    {
        using var target = new MemoryStream();
        using var sender = new PacketSender(target);
        Switch(sender.SwitchTo, () => CipherCases.CreateSmall(names), true);
        foreach (var size in new[] { 1, 60, 20 })
        {
            await SendAsync(sender, new byte[size]);
        }
        var mutator = new Mutator(Mutator.Seed, [target.ToArray()]);
        // Each case costs a buffer of 64 KB; CipherFuzzTests has the many cases.
        for (var i = 0; i < Mutator.Cases / 10; i++)
        {
            var bytes = mutator.Next();
            await EndsAsync(bytes, i);
        }

        async Task EndsAsync(byte[] bytes, int number)
        {
            using var stream = new Script(bytes, (number % 50) + 1);
            using var reader = new PacketReader(stream);
            Switch(reader.SwitchTo, () => CipherCases.CreateSmall(names), true);
            try
            {
                for (var packets = 0; packets < 4; packets++)
                {
                    await reader.ReadAsync(CancellationToken.None);
                }
            }
            catch (Exception e) when (e is ProtocolException or EndOfStreamException)
            {
                // The expected end.
                return;
            }
            Assert.Fail($"Case {number} of seed {Mutator.Seed} has more packets than were sent.");
        }
    }

    private static void Switch(
        Action<PacketCipher, bool> switchTo,
        Func<PacketCipher> create,
        bool strict
    ) =>
#pragma warning disable CA2000 // The reader or the sender owns the cipher from here on.
        switchTo(create(), strict);
#pragma warning restore CA2000

    private static Task SendAsync(PacketSender sender, byte[] payload) =>
        SendWithAsync(sender, payload, CancellationToken.None);

    private static Task SendWithAsync(PacketSender sender, byte[] payload, CancellationToken cancel)
    {
        var writer = sender.Start();
        writer.Bytes(payload);
        return sender.SendAsync(writer.Length, cancel).AsTask();
    }

    private static async Task<byte[]> ReadAsync(PacketReader reader) =>
        (await reader.ReadAsync(CancellationToken.None)).ToArray();
}
