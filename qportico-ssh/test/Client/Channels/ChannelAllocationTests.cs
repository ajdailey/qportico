using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>A packet of data costs no allocation. The smallest one would be 24 bytes.</summary>
public sealed class ChannelAllocationTests
{
    private const int _packets = 10_000;

    /// <summary>One segment of the buffer, and the exception at the end of the stream.</summary>
    private const int _once = 100_000;

    [Fact]
    public async Task Receiving_allocates_nothing_for_a_packet()
    {
        MemoryLane? lane = null;
        await using var open = await OpenAsync(near => lane = new MemoryLane(near));
        var (sender, channels, channel) = OpenChannel(open);
        for (var i = 0; i < _packets; i++)
        {
            await open.Host.SendAsync(OpenLink.Data((int)channel.Number, size: 1));
        }
        lane!.Detach(await DrainAsync(open.Host.Near));
        var requests = new GlobalRequests(sender);
        var loop = new ReceiveLoop(
            open.Link,
            channels,
            requests,
            new ChannelOpeners(
                sender,
                channels,
                new HostListeners(requests, new TestLog(), TimeProvider.System),
                agent: null
            ),
            sender
        );

        var before = GC.GetAllocatedBytesForCurrentThread();
        var running = loop.RunAsync();
        var used = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(running.IsFaulted, "The loop did not run through.");
        await Assert.ThrowsAsync<EndOfStreamException>(() => running);
        Assert.InRange(used, 0, _once);

        var stream = new ChannelStream(channel);
        var buffer = new byte[1];
        before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < _packets; i++)
        {
            var reading = stream.ReadAsync(buffer, CancellationToken.None);
            if (!reading.IsCompletedSuccessfully || await reading != (1, false))
            {
                Assert.Fail($"Read {i} did not find its byte.");
            }
        }
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, _packets);
    }

    [Fact]
    public async Task Sending_allocates_nothing_for_a_packet()
    {
        MemoryLane? lane = null;
        await using var open = await OpenAsync(near => lane = new MemoryLane(near));
        var (sender, _, channel) = OpenChannel(open);
        lane!.Detach(default(ReadOnlyMemory<byte>));
        var writing = new ChannelStream(channel)
            .WriteAsync(new byte[_packets], CancellationToken.None)
            .AsTask();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var running = sender.RunAsync();
        var used = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(_packets, lane.Writes);
        await writing.Bounded();
        Assert.InRange(used, 0, _once);
        sender.Stop();
        await running.Bounded();
    }

    private static Task<OpenLink> OpenAsync(Func<Stream, Stream> wrap) =>
        OpenLink.CreateAsync(cipher: "aes256-gcm@openssh.com", wrap: wrap);

    /// <summary>A channel the host has opened, with packets of one byte to the host.</summary>
    private static (SendLoop Sender, ChannelTable Channels, Channel Channel) OpenChannel(
        OpenLink open
    )
    {
        var sender = new SendLoop(open.Link);
        var channels = new ChannelTable(sender);
        var channel = channels.Open(SessionChannel.CommandWindow, (_, _) => { });
        // The send flow does not run yet, so its part is done here.
        Assert.NotNull(channel.TakeShort());
        channel.Confirm(new ChannelOpenConfirmation(channel.Number, 5, uint.MaxValue, 1));
        return (sender, channels, channel);
    }

    /// <summary>All the host has sent and the client has not read.</summary>
    private static async Task<byte[]> DrainAsync(DuplexStream near)
    {
        near.Dispose();
        using var all = new MemoryStream();
        var buffer = new byte[1 << 16];
        int count;
        while ((count = await near.ReadAsync(buffer)) > 0)
        {
            all.Write(buffer, 0, count);
        }
        return all.ToArray();
    }
}
