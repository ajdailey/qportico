using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Transport;

/// <summary>The time a host has for new keys, which counts without progress.</summary>
public sealed class NewKeysTimeTests
{
    private static readonly TimeSpan _almost = TimeSpan.FromSeconds(60) - TimeSpan.FromTicks(1);

    private static readonly byte[] _ignore =
    [
        MessageType.Ignore,
        .. Wired.Strings("mock"u8.ToArray()),
    ];

    /// <summary>
    /// A host that stops at any point: after 60 s both flows end, whatever they wait for. While our
    /// <c>KEXINIT</c> cannot go out, it has the time in all.
    /// </summary>
    [Theory]
    [InlineData("before its KEXINIT")]
    [InlineData("before its reply")]
    [InlineData("before its NEWKEYS")]
    [InlineData("before it takes anything")]
    public async Task An_exchange_that_never_ends_is_ended(string stop)
    {
        var time = new ManualTime();
        var we = stop == "before its KEXINIT";
        var full = stop == "before it takes anything";
        await using var open = await OpenLink.CreateAsync(
            time,
            new RekeyPolicy(time) { MostPackets = we ? 1 : uint.MaxValue },
            room: full ? 1 : int.MaxValue
        );
        if (full)
        {
            await open.SendAsync(0).Bounded();
        }
        var reading = open.ReadAsync();
        Task? sending = null;
        if (we || full)
        {
            sending = open.SendAsync(1);
        }
        if (we)
        {
            await open.Host.ReadInitAsync();
            // It goes on sending, which does not count.
            await open.Host.SendAsync(_ignore);
        }
        else
        {
            await open.Host.SendInitAsync();
        }
        if (stop == "before its reply" || stop == "before its NEWKEYS")
        {
            await open.Host.ReadInitAsync();
        }
        if (stop == "before its NEWKEYS")
        {
            await open.Host.ReplyAsync();
            await open.Host.ReadNewKeysAsync();
        }
        else if (stop == "before its reply")
        {
            await open.Host.ReadAsync(MessageType.ExchangeInit);
            sending = open.SendAsync(1);
        }
        var limit = full ? ExchangeDeadline.MostTime : ExchangeDeadline.Limit;
        await time.DueIn(limit).Bounded();

        time.Advance(limit - TimeSpan.FromTicks(1));
        // The connection is still there: this fails on a closed one.
        if (!full)
        {
            await open.Host.SendAsync(_ignore);
        }
        Assert.False(reading.IsCompleted);
        time.Advance(TimeSpan.FromTicks(1));

        var failure = await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
        Assert.Contains($"{limit.TotalSeconds} s", failure.Message);
        sending ??= open.SendAsync(1);
        await Assert.ThrowsAsync<ProtocolException>(() => sending.Bounded());
    }

    /// <summary>
    /// A slow connection can hold a whole window of data before the host's KEXINIT: as long as it
    /// arrives, the host is not late. The full time counts from the last of it.
    /// </summary>
    [Theory]
    [InlineData(MessageType.ChannelData)]
    [InlineData(MessageType.ChannelExtendedData)]
    public async Task Data_under_way_starts_the_time_again(byte type)
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(
            time,
            new RekeyPolicy(time) { MostPackets = 1 }
        );
        var sending = open.SendAsync(1);
        await open.Host.ReadInitAsync();
        await time.DueIn(ExchangeDeadline.Limit).Bounded();
        for (var i = 0; i < 3; i++)
        {
            time.Advance(_almost);
            await open.Host.SendAsync(ChannelMessage(type, [1]));
            await open.Link.ReadAsync(CancellationToken.None).AsTask().Bounded();
        }

        var reading = open.ReadAsync();
        time.Advance(_almost);
        await open.Host.SendAsync(_ignore);
        Assert.False(reading.IsCompleted);
        time.Advance(TimeSpan.FromTicks(1));

        await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
        await Assert.ThrowsAsync<ProtocolException>(() => sending.Bounded());
    }

    /// <summary>One byte each 59 s would keep the exchange open, and what we send held, for years.</summary>
    [Fact]
    public async Task Data_under_way_keeps_an_exchange_open_for_five_minutes_at_most()
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(
            time,
            new RekeyPolicy(time) { MostPackets = 1 }
        );
        var sending = open.SendAsync(1);
        await open.Host.ReadInitAsync();
        await time.DueIn(ExchangeDeadline.Limit).Bounded();
        for (var i = 0; i < 5; i++)
        {
            time.Advance(TimeSpan.FromSeconds(59));
            await open.Host.SendAsync(OpenLink.Data(i, 1));
            Assert.Equal(i, await open.ReadAsync().Bounded());
        }
        var reading = open.ReadAsync();
        time.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1));
        await open.Host.SendAsync(_ignore);
        Assert.False(reading.IsCompleted);

        time.Advance(TimeSpan.FromTicks(1));

        var failure = await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
        Assert.Contains("300 s", failure.Message);
        await Assert.ThrowsAsync<ProtocolException>(() => sending.Bounded());
    }

    /// <summary>What no window bounds would keep the exchange open for good.</summary>
    [Theory]
    [InlineData("no data")]
    [InlineData("no extended data")]
    [InlineData("a window grant")]
    [InlineData("a global request")]
    public async Task What_no_window_bounds_does_not_start_the_time_again(string what)
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(
            time,
            new RekeyPolicy(time) { MostPackets = 1 }
        );
        var sending = open.SendAsync(1);
        await open.Host.ReadInitAsync();
        await time.DueIn(ExchangeDeadline.Limit).Bounded();
        time.Advance(_almost);
        await open.Host.SendAsync(
            what switch
            {
                "no data" => ChannelMessage(MessageType.ChannelData, []),
                "no extended data" => ChannelMessage(MessageType.ChannelExtendedData, []),
                "a window grant" => [MessageType.WindowAdjust, 0, 0, 0, 0, 0, 0, 0, 1],
                _ => [MessageType.GlobalRequest, 0, 0, 0, 1, (byte)'x', 0],
            }
        );
        await open.Link.ReadAsync(CancellationToken.None).AsTask().Bounded();

        time.Advance(TimeSpan.FromTicks(1));

        await Assert.ThrowsAsync<ProtocolException>(() => open.ReadAsync().Bounded());
        await Assert.ThrowsAsync<ProtocolException>(() => sending.Bounded());
    }

    /// <summary>
    /// An upload on a slow connection: the host reads for longer than 60 s before it comes to our
    /// <c>KEXINIT</c>, and its grants show that. They count up to what we have sent, as a host can grant
    /// for nothing.
    /// </summary>
    [Fact]
    public async Task Grants_for_sent_data_start_the_time_again()
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(
            time,
            new RekeyPolicy(time) { MostPackets = 2 }
        );
        await open.SendAsync(0, size: 100).Bounded();
        Assert.Equal(0, await open.HostReadAsync());
        var sending = open.SendAsync(1);
        await open.Host.ReadInitAsync();
        await time.DueIn(ExchangeDeadline.Limit).Bounded();
        foreach (var bytes in new byte[] { 60, 40 })
        {
            time.Advance(_almost);
            await GrantAsync(bytes);
        }

        // All of the data has been read, so these mean nothing.
        time.Advance(_almost);
        await GrantAsync(100);
        time.Advance(TimeSpan.FromTicks(1));

        await Assert.ThrowsAsync<ProtocolException>(() => open.ReadAsync().Bounded());
        await Assert.ThrowsAsync<ProtocolException>(() => sending.Bounded());

        async Task GrantAsync(byte bytes)
        {
            await open.Host.SendAsync([MessageType.WindowAdjust, 0, 0, 0, 0, 0, 0, 0, bytes]);
            await open.Link.ReadAsync(CancellationToken.None).AsTask().Bounded();
        }
    }

    /// <summary>
    /// After the host's KEXINIT nothing starts the time again: neither that message, nor the next
    /// steps, nor what may come between them. It goes on from the last data.
    /// </summary>
    [Fact]
    public async Task After_the_hosts_KEXINIT_nothing_starts_the_time_again()
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(
            time,
            new RekeyPolicy(time) { MostPackets = 1 }
        );
        var sending = open.SendAsync(1);
        await open.Host.ReadInitAsync();
        await time.DueIn(ExchangeDeadline.Limit).Bounded();
        time.Advance(TimeSpan.FromSeconds(50));
        await open.Host.SendAsync(OpenLink.Data(7, 1));
        Assert.Equal(7, await open.ReadAsync().Bounded());

        var reading = open.ReadAsync();
        time.Advance(TimeSpan.FromSeconds(20));
        await open.Host.SendInitAsync();
        // Our value is the answer to it, so the client has taken it.
        await open.Host.ReplyAsync();
        time.Advance(TimeSpan.FromSeconds(20));
        await open.Host.SendAsync(_ignore);
        await open.Host.ReadNewKeysAsync();
        // Our side has its new keys, so what they held goes out.
        await sending.Bounded();
        Assert.Equal(1, await open.HostReadAsync());
        time.Advance(TimeSpan.FromSeconds(20) - TimeSpan.FromTicks(1));
        await open.Host.SendAsync(_ignore);
        Assert.False(reading.IsCompleted);
        time.Advance(TimeSpan.FromTicks(1));

        await Assert.ThrowsAsync<ProtocolException>(() => reading.Bounded());
    }

    /// <summary>The time belongs to one exchange, and ends with it.</summary>
    [Fact]
    public async Task A_finished_exchange_has_no_limit()
    {
        var time = new ManualTime();
        await using var open = await OpenLink.CreateAsync(time);
        for (var round = 0; round < 3; round++)
        {
            var reading = open.ReadAsync();
            await open.Host.SendInitAsync();
            await open.Host.ReadInitAsync();
            time.Advance(TimeSpan.FromSeconds(40));
            await open.Host.ReplyAsync();
            await open.Host.NewKeysAsync();
            await open.Host.SendAsync(OpenLink.Data(round));
            Assert.Equal(round, await reading.Bounded());

            time.Advance(TimeSpan.FromSeconds(100));
        }
    }

    /// <summary>Plain or extended data for channel 0.</summary>
    private static byte[] ChannelMessage(byte type, byte[] data) =>
        [
            type,
            0,
            0,
            0,
            0,
            .. type == MessageType.ChannelExtendedData ? new byte[] { 0, 0, 0, 1 } : [],
            .. Wired.Strings(data),
        ];
}
