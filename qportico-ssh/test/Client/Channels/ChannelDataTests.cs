using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>Data in both directions: windows, turns, and what a cancel leaves behind.</summary>
public sealed class ChannelDataTests
{
    private const int _window = SessionChannel.CommandWindow;

    /// <summary>
    /// The host gets nothing back while the reader has taken less than half the window, then all of it at
    /// once.
    /// </summary>
    [Fact]
    public async Task The_window_comes_back_by_halves()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        var buffer = new byte[Channel.MostData];
        for (var sent = 0; sent < _window; sent += buffer.Length)
        {
            await scene.SendDataAsync(number, new byte[Channel.MostData]);
        }

        await ReadAsync((_window / 2) - 1);
        await command.WriteAsync("before"u8.ToArray(), CancellationToken.None);
        Assert.Equal("before"u8.ToArray(), await scene.ReadDataAsync(number));
        await ReadAsync(1);

        Assert.Equal((uint)_window / 2, await scene.ReadGrantAsync(number));
        for (var sent = 0; sent < _window / 2; sent += buffer.Length)
        {
            await scene.SendDataAsync(number, new byte[Channel.MostData]);
        }
        await ReadAsync(_window);

        async Task ReadAsync(int count)
        {
            while (count > 0)
            {
                var most = buffer.AsMemory(0, Math.Min(count, buffer.Length));
                count -= (await command.ReadAsync(most, CancellationToken.None)).Count;
            }
        }
    }

    /// <summary>One channel nobody reads, and one the host takes nothing on.</summary>
    [Fact]
    public async Task A_stuck_channel_holds_up_no_other()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (stuck, stuckNumber) = await scene.StartAsync(window: 5);
        var (other, number) = await scene.StartAsync();
        for (var sent = 0; sent < _window; sent += Channel.MostData)
        {
            await scene.SendDataAsync(stuckNumber, new byte[Channel.MostData]);
        }
        var waiting = stuck.WriteAsync(new byte[6], CancellationToken.None).AsTask();
        Assert.Equal(5, (await scene.ReadDataAsync(stuckNumber)).Length);

        for (byte i = 0; i < 100; i++)
        {
            await other.WriteAsync(new byte[] { i }, CancellationToken.None).AsTask().Bounded();
            Assert.Equal([i], await scene.ReadDataAsync(number));
            await scene.SendDataAsync(number, [i]);
            var buffer = new byte[2];
            Assert.Equal((1, false), await other.ReadAsync(buffer, CancellationToken.None));
            Assert.Equal(i, buffer[0]);
        }

        Assert.False(waiting.IsCompleted);
        await scene.GrantAsync(stuckNumber, 1);
        Assert.Single(await scene.ReadDataAsync(stuckNumber));
        await waiting.Bounded();
    }

    /// <summary>
    /// The host takes one packet at a time, so both channels have data ready all the while: their packets
    /// alternate.
    /// </summary>
    [Fact]
    public async Task Ready_channels_take_turns()
    {
        await using var scene = await ChannelScene.CreateAsync(room: 1);
        var (first, one) = await scene.StartAsync(most: 1_000);
        var (second, two) = await scene.StartAsync(most: 1_000);

        var writing = Task.WhenAll(
            first.WriteAsync(new byte[20_000], CancellationToken.None).AsTask(),
            second.WriteAsync(new byte[20_000], CancellationToken.None).AsTask()
        );
        var order = new List<uint>();
        while (order.Count < 40)
        {
            var data = ChannelData.Parse(await scene.Host.ReadAsync(MessageType.ChannelData));
            Assert.Equal(1_000, data.Data.Length);
            order.Add(data.Recipient - ChannelScene.Offset);
        }
        await writing.Bounded();

        // Until the second write arrives the first is alone, and what waits in the stream is old.
        var start =
            order.IndexOf(two) < order.IndexOf(one) ? order.IndexOf(one) : order.IndexOf(two);
        var both = order[start..];
        both = both[..(2 * Math.Min(both.Count(n => n == one), both.Count(n => n == two)))];
        Assert.InRange(both.Count, 2, 40);
        Assert.All(both.Zip(both.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
    }

    /// <summary>Requests, grants and answers go before the data of a long write.</summary>
    [Fact]
    public async Task Short_messages_pass_a_long_write()
    {
        await using var scene = await ChannelScene.CreateAsync(room: 1);
        var (command, number) = await scene.StartAsync(most: 1_000);
        var writing = command.WriteAsync(new byte[500_000], CancellationToken.None).AsTask();
        await scene.ReadDataAsync(number);

        await scene.RequestAsync(number, "mock", [], wantReply: true);

        var packets = 0;
        while ((await scene.Host.ReadAnyAsync())[0] != MessageType.ChannelFailure)
        {
            packets++;
        }
        Assert.InRange(packets, 0, 400);
        scene.Host.HangUp();
        await Assert.ThrowsAnyAsync<IOException>(() => writing.Bounded());
    }

    [Fact]
    public async Task A_canceled_read_loses_nothing()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        var buffer = new byte[2];
        for (byte round = 0; round < 50; round++)
        {
            using var cancel = new CancellationTokenSource();
            var reading = command.ReadAsync(buffer, cancel.Token).AsTask();
            var sending = scene.SendDataAsync(number, [round]);
            await cancel.CancelAsync();
            try
            {
                Assert.Equal((1, false), await reading.Bounded());
            }
            catch (OperationCanceledException)
            {
                var next = command.ReadAsync(buffer, CancellationToken.None).AsTask();
                Assert.Equal((1, false), await next.Bounded());
            }
            Assert.Equal(round, buffer[0]);
            await sending;
        }
    }

    [Fact]
    public async Task A_second_read_at_once_is_an_error()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        var first = command.ReadAsync(new byte[1], CancellationToken.None).AsTask();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            command.ReadAsync(new byte[1], CancellationToken.None).AsTask()
        );

        await scene.SendDataAsync(number, [1]);
        Assert.Equal((1, false), await first.Bounded());
    }

    /// <summary>
    /// The first write is taken and goes out whole; the second waits behind it and is not sent at all.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(100_000)]
    public async Task A_canceled_write_is_sent_whole_or_not_at_all(int size)
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync(window: 0);
        using var cancel = new CancellationTokenSource();
        var first = command.WriteAsync(Filled(1, size), cancel.Token).AsTask();
        var second = command.WriteAsync(Filled(2, size), cancel.Token).AsTask();

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.Bounded());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.Bounded());
        await scene.GrantAsync(number, 1 << 20);
        await command.WriteAsync(Filled(3, size), CancellationToken.None).AsTask().Bounded();
        command.CloseInput();

        var received = new List<byte>();
        byte[] message;
        while ((message = await scene.Host.ReadAnyAsync())[0] == MessageType.ChannelData)
        {
            received.AddRange(ChannelData.Parse(message).Data);
        }
        Assert.Equal(MessageType.ChannelEof, message[0]);
        Assert.Equal([.. Filled(1, size), .. Filled(3, size)], received);
    }

    /// <summary>The buffer is cleared of what a user typed once it is sent.</summary>
    [Fact]
    public void Sent_input_is_cleared()
    {
        var slot = new SendSlot();
        slot.Open(100, 4);
        _ = slot.Fill("secret"u8);
        var first = slot.Take();
        slot.Sent(isOut: true);
        var second = slot.Take();
        Assert.Equal("et"u8, slot.Part(second.Start, second.Count));

        slot.Sent(isOut: true);

        Assert.Equal((0, 4), first);
        Assert.Equal(new byte[6], slot.Part(0, 6));
    }

    /// <summary>A packet under way keeps its bytes until it is out: encrypting them runs elsewhere.</summary>
    [Fact]
    public async Task An_aborted_write_keeps_the_packet_under_way()
    {
        var slot = new SendSlot();
        slot.Open(100, 4);
        var writing = slot.Fill("secret"u8);
        var part = slot.Take();

        slot.Abort();

        Assert.False(await writing.Bounded());
        Assert.False(slot.HasPacket);
        Assert.Equal("secr"u8, slot.Part(part.Start, part.Count));
        slot.Sent(isOut: true);
        Assert.Throws<NullReferenceException>(() => slot.Part(0, 1).Length);
    }

    /// <summary>The host's EOF ends the output, and the input goes on; the other way round too.</summary>
    [Fact]
    public async Task Each_direction_ends_alone()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        await scene.SendDataAsync(number, [1]);
        await scene.SendAsync(MessageType.ChannelEof, number);

        Assert.Equal((1, false), await command.ReadAsync(new byte[9], CancellationToken.None));
        Assert.Equal((0, false), await command.ReadAsync(new byte[9], CancellationToken.None));
        await command.WriteAsync(new byte[] { 2 }, CancellationToken.None);
        Assert.Equal([2], await scene.ReadDataAsync(number));

        var (other, otherNumber) = await scene.StartAsync();
        other.CloseInput();
        await scene.ReadAsync(MessageType.ChannelEof, otherNumber);
        await scene.SendDataAsync(otherNumber, [3]);
        Assert.Equal((1, false), await other.ReadAsync(new byte[9], CancellationToken.None));
    }

    /// <summary>Kinds of extended data no document has use up the window, and it comes back.</summary>
    [Fact]
    public async Task Unknown_extended_data_is_dropped_and_granted_back()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();

        for (var sent = 0; sent < _window / 2; sent += Channel.MostData)
        {
            await scene.SendDataAsync(number, new byte[Channel.MostData], kind: 2);
        }

        Assert.Equal((uint)_window / 2, await scene.ReadGrantAsync(number));
        await scene.SendDataAsync(number, [7], kind: 1);
        Assert.Equal((1, true), await command.ReadAsync(new byte[9], CancellationToken.None));
    }

    private static byte[] Filled(byte value, int size)
    {
        var data = new byte[size];
        Array.Fill(data, value);
        return data;
    }
}
