using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>New keys in the middle of transfers. No byte is lost, doubled or out of place.</summary>
public sealed class ChannelRekeyTests
{
    private const int _packets = 400;
    private const int _size = 3_000;

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public async Task Transfers_go_on_through_new_keys(bool up, bool down, bool hostAsks)
    {
        await using var scene = await ChannelScene.CreateAsync(
            policy: new RekeyPolicy(TimeProvider.System)
            {
                MostPackets = hostAsks ? uint.MaxValue : 50,
            }
        );
        var (command, number) = await scene.StartAsync(window: 1 << 30, most: _size);
        var input = up ? Counted(_packets * _size) : [];
        var received = new List<byte>();
        var exchanges = 0;

        var playing = PlayAsync();
        var writing = WriteAsync();
        var reading = command.ReadToEndAsync();
        await Extensions.Together(
            "Transfer",
            ("host", playing),
            ("writer", writing),
            ("reader", reading)
        );

        Assert.Equal(input, received);
        Assert.Equal(down ? Counted(_packets * _size) : [], (await reading).Output);
        Assert.InRange(exchanges, 4, 100);

        async Task WriteAsync()
        {
            await command.WriteAsync(input, CancellationToken.None);
            command.CloseInput();
        }

        // One flow: it sends a packet, then reads what the client must have sent by then.
        async Task PlayAsync()
        {
            var output = Counted(_packets * _size);
            var ended = false;
            for (var i = 0; i < _packets; i++)
            {
                if (hostAsks && i % 40 == 20)
                {
                    await scene.Host.SendInitAsync();
                    var message = await scene.Host.ReadAnyAsync();
                    while (message[0] != MessageType.KeyExchangeInit)
                    {
                        Take(message);
                        message = await scene.Host.ReadAnyAsync();
                    }
                    scene.Host.TakeInit(message);
                    await scene.Host.ReplyAsync();
                    await scene.Host.NewKeysAsync();
                    exchanges++;
                }
                if (down)
                {
                    await scene.SendDataAsync(number, output[(i * _size)..((i + 1) * _size)]);
                }
                else
                {
                    // The client counts these packets too, so it asks for new keys in both cases.
                    await scene.GrantAsync(number, 1);
                }
                // A request of the host always has an answer, which ends this round.
                await scene.RequestAsync(number, "mock", [], wantReply: true);
                while (await ReadOneAsync() != MessageType.ChannelFailure)
                {
                    // Data, a grant, or new keys.
                }
            }
            while (!ended)
            {
                await ReadOneAsync();
            }
            await scene.SendAsync(MessageType.ChannelEof, number);

            async Task<byte> ReadOneAsync()
            {
                var message = await scene.Host.ReadAnyAsync();
                if (message[0] == MessageType.KeyExchangeInit)
                {
                    scene.Host.TakeInit(message);
                    await scene.Host.SendInitAsync();
                    await scene.Host.ReplyAsync();
                    await scene.Host.NewKeysAsync();
                    exchanges++;
                }
                else
                {
                    Take(message);
                }
                return message[0];
            }

            void Take(byte[] message)
            {
                if (message[0] == MessageType.ChannelData)
                {
                    Assert.False(ended, "Data came after EOF.");
                    received.AddRange(ChannelData.Parse(message).Data);
                }
                ended |= message[0] == MessageType.ChannelEof;
            }
        }
    }

    /// <summary>
    /// Between its KEXINIT and its NEWKEYS the host may send nothing for a channel (RFC 4253 Sec 7.1).
    /// </summary>
    [Fact]
    public async Task Data_after_the_hosts_KEXINIT_ends_the_connection()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        var reading = command.ReadAsync(new byte[1], CancellationToken.None).AsTask();

        await scene.Host.SendInitAsync();
        await scene.SendDataAsync(number, [1]);

        await ChannelScene.LostAsync(reading, SshFailure.Other);
        var sent = await scene.Host.ReadToEndAsync();
        Assert.All(sent, type => Assert.InRange(type, (byte)20, (byte)49));
    }

    private static byte[] Counted(int size)
    {
        var data = new byte[size];
        for (var i = 0; i < size; i++)
        {
            // Not a divisor of a packet: a lost or doubled packet shows.
            data[i] = (byte)(i % 251);
        }
        return data;
    }
}
