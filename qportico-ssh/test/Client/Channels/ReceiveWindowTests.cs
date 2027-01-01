using System.Collections.Concurrent;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// Counts a channel's window on both sides while a host uses all of it at once, a reader takes data in odd pieces and
/// the send flow sends the grants, each in a flow of its own.
/// </summary>
public sealed class ReceiveWindowTests
{
    private const int _window = 64 * 1024;
    private const int _messages = 2_000;

    /// <summary>The counts say whose is wrong.</summary>
    [Fact]
    public void One_byte_too_many_shows_what_was_counted()
    {
        var window = new ReceiveWindow(10);
        window.Use(6);
        window.Release(6);
        Assert.Equal(6, window.TakeGrant());
        window.Use(10);

        var e = Assert.Throws<ProtocolException>(() => window.Use(1));

        Assert.EndsWith(
            "17 bytes, 1 of them now; window 10, granted 6, read or dropped 6.",
            e.Message
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_host_that_keeps_to_its_grants_is_never_refused(int seed)
    {
        await using var open = await OpenLink.CreateAsync();
        var channel = new ChannelTable(new SendLoop(open.Link)).Open(
            _window,
            null,
            new OwnRequest("direct-tcpip", default)
        );
        Assert.Equal(MessageType.ChannelOpen, channel.TakeShort()?.Type);
        channel.Confirm(new ChannelOpenConfirmation(channel.Number, 7, 1, 1));
        using var grants = new SemaphoreSlim(0);
        using var changed = new SemaphoreSlim(0);
        var coming = new ConcurrentQueue<int>();
        using var ended = new CancellationTokenSource();
        long sent = 0;
        long read = 0;
        long dropped = 0;
        long granted = 0;

        await Extensions.Together(
            "Window",
            ("host", Task.Run(HostAsync, CancellationToken.None)),
            ("reader", Task.Run(ReadAsync, CancellationToken.None)),
            ("sender", Task.Run(GrantAsync, CancellationToken.None))
        );

        Assert.Equal(sent, read + dropped);
        // Nothing is granted twice, and the host has used far more than its first window.
        Assert.InRange(granted, 100 * _window, sent);

        async Task HostAsync()
        {
#pragma warning disable CA5394 // The seed repeats a failure.
            var random = new Random(seed);
#pragma warning restore CA5394
            var left = _window;
            var data = new byte[Channel.MostData];
            for (var i = 0; i < _messages; i++)
            {
                while (left == 0 || !coming.IsEmpty)
                {
                    await grants.WaitAsync(ended.Token);
                    Assert.True(coming.TryDequeue(out var more));
                    left += more;
                }
#pragma warning disable CA5394 // The seed repeats a failure.
                var count = Math.Min(left, random.Next(1, data.Length));
                uint? kind = random.Next(4) switch
                {
                    0 => ChannelData.ErrorOutput,
                    // Unknown, so nobody reads it.
                    1 => 9,
                    _ => null,
                };
#pragma warning restore CA5394
                dropped += kind == 9 ? count : 0;
                sent += count;
                left -= count;
                var message = Wired.Bytes(
                    (ref writer) =>
                    {
                        writer.Byte(
                            kind is null ? MessageType.ChannelData : MessageType.ChannelExtendedData
                        );
                        writer.UInt32(channel.Number);
                        if (kind is { } value)
                        {
                            writer.UInt32(value);
                        }
                        writer.String(data.AsSpan(0, count));
                    }
                );
                channel.Receive(ChannelData.Parse(message));
                changed.Release();
            }
            channel.EndOutput();
        }

        async Task ReadAsync()
        {
            var buffer = new byte[7_919];
            while (true)
            {
                if (channel.TryRead(buffer) is not { } part)
                {
                    await channel.Readable.WaitAsync(CancellationToken.None).AsTask().Bounded();
                }
                else if (part.Count == 0)
                {
                    await ended.CancelAsync();
                    return;
                }
                else
                {
                    read += part.Count;
                    changed.Release();
                }
            }
        }

        async Task GrantAsync()
        {
            try
            {
                while (true)
                {
                    await changed.WaitAsync(ended.Token);
                    if (channel.TakeShort() is { } message)
                    {
                        Assert.Equal(MessageType.WindowAdjust, message.Type);
                        granted += message.First;
                        coming.Enqueue((int)message.First);
                        grants.Release();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The reader has seen the end.
            }
        }
    }
}
