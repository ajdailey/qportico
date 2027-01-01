using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>A host that sends without end cannot make the program grow.</summary>
public sealed class HostFloodTests
{
    private const int _many = 100_000;

    /// <summary>The host reads none of the answers.</summary>
    [Theory]
    [InlineData("global")]
    [InlineData("channel")]
    [InlineData("open")]
    [InlineData("tunnel")]
    [InlineData("unknown")]
    public async Task Answers_nobody_reads_end_the_connection(string kind)
    {
        await using var scene = await ChannelScene.CreateAsync(room: 4);
        var (_, number) = await scene.StartAsync();

        var sent = await FloodAsync(scene, kind, number, _many);

        // What the stream holds, and the one in the send flow, come on top.
        Assert.InRange(sent, SendLoop.MostAnswers, SendLoop.MostAnswers + 20);
        await scene.Connection.Closed.WaitAsync();
        var next = scene.Connection.StartCommandAsync("next", CancellationToken.None);
        await ChannelScene.LostAsync(next, SshFailure.Other);
    }

    /// <summary>A host that reads its answers can ask as often as it likes.</summary>
    [Theory]
    [InlineData("global")]
    [InlineData("channel")]
    [InlineData("open")]
    public async Task Answers_the_host_reads_do_not_count(string kind)
    {
        const int some = 5 * SendLoop.MostAnswers;
        // The host never has more questions open than this, however slow its reader is.
        using var open = new SemaphoreSlim(SendLoop.MostAnswers / 2);
        await using var scene = await ChannelScene.CreateAsync(room: 4);
        var (_, number) = await scene.StartAsync();

        var reading = ReadAsync();
#pragma warning disable CA2025 // Both are awaited before it is disposed.
        var flooding = FloodAsync(scene, kind, number, some, open);
#pragma warning restore CA2025
        await Extensions.Together(flooding, reading);

        Assert.Equal(some, await flooding);
        await scene.StartAsync();

        async Task ReadAsync()
        {
            for (var i = 0; i < some; i++)
            {
                await scene.Host.ReadAnyAsync();
                open.Release();
            }
        }
    }

    /// <summary>Messages of unknown types are bounded for the life of the connection.</summary>
    [Fact]
    public async Task Unknown_messages_end_the_connection_although_the_host_reads()
    {
        await using var scene = await ChannelScene.CreateAsync();
        for (var i = 0; i < ReceiveLoop.MostUnknown; i++)
        {
            await scene.Host.SendAsync([192]);
            await scene.Host.ReadAsync(MessageType.Unimplemented);
        }

        await scene.Host.SendAsync([192]);

        await scene.Connection.Closed.WaitAsync();
        Assert.Empty(await scene.Host.ReadToEndAsync());
    }

    /// <summary>A byte in each packet. <see cref="ReceiveBufferTests"/> has the memory they take.</summary>
    [Fact]
    public async Task Single_bytes_nobody_reads_arrive_complete()
    {
        const int some = 20_000;
        await using var scene = await ChannelScene.CreateAsync(room: 64);
        var (command, number) = await scene.StartAsync();
        for (var i = 0; i < some; i++)
        {
            await scene.SendDataAsync(number, [(byte)i], kind: i % 2 == 0 ? null : 1);
        }

        // The last byte has arrived when the host's next request is answered.
        await scene.RequestAsync(number, "mock", [], wantReply: true);
        await scene.ReadAsync(MessageType.ChannelFailure, number);

        await scene.SendAsync(MessageType.ChannelEof, number);
        var (output, error) = await command.ReadToEndAsync();
        Assert.Equal((some / 2, some / 2), (output.Length, error.Length));
    }

    /// <summary>Sends until the client hangs up.</summary>
    /// <param name="scene">The connection.</param>
    /// <param name="kind">What it sends.</param>
    /// <param name="number">Our number of a channel.</param>
    /// <param name="most">Ends it.</param>
    /// <param name="open">Taken for each message; null does not hold it back.</param>
    private static async Task<int> FloodAsync(
        ChannelScene scene,
        string kind,
        uint number,
        int most,
        SemaphoreSlim? open = null
    )
    {
        for (var i = 0; i < most; i++)
        {
            if (open is not null)
            {
                await open.WaitAsync(CancellationToken.None).Bounded();
            }
            try
            {
                await (
                    kind switch
                    {
                        "global" => scene.SendAsync(
                            (ref writer) =>
                                new GlobalRequest { Name = "mock", WantReply = true }.Write(
                                    ref writer
                                )
                        ),
                        "channel" => scene.RequestAsync(number, "mock", [], wantReply: true),
                        "tunnel" => HostTunnel.ConnectAsync(scene, 1),
                        "open" => scene.SendAsync(
                            (ref writer) =>
                                new ChannelOpen
                                {
                                    Type = "mock",
                                    Sender = 1,
                                    Window = 1,
                                    MaximumPacket = 1,
                                }.Write(ref writer)
                        ),
                        _ => scene.Host.SendAsync([192]),
                    }
                );
            }
            catch (IOException)
            {
                return i;
            }
        }
        return most;
    }
}
