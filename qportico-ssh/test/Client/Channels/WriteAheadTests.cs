using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Client.Transport;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>Writes that return before their data is out, as a tunnel makes them.</summary>
public sealed class WriteAheadTests
{
    /// <summary>Nothing is sent here, as with a host that takes nothing.</summary>
    [Fact]
    public async Task Only_so_much_waits_for_a_stuck_host()
    {
        await using var open = await OpenLink.CreateAsync();
        var (stream, channel) = OpenChannel(open);
        await WriteAsync(stream).Bounded();

        var next = WriteAsync(stream);
        var end = stream.FlushAsync(CancellationToken.None);

        Assert.False(next.IsCompleted || end.IsCompleted);
        channel.Dispose();
        await Assert.ThrowsAsync<IOException>(() => next.Bounded());
        await Assert.ThrowsAsync<IOException>(() => end.Bounded());
    }

    [Fact]
    public async Task A_failure_after_the_write_shows_in_the_next_call()
    {
        await using var open = await OpenLink.CreateAsync();
        var (stream, channel) = OpenChannel(open);
        await WriteAsync(stream).Bounded();

        channel.Lose(new SshException(SshFailure.ConnectionLost, "mock"));

        await Assert.ThrowsAnyAsync<IOException>(() => stream.FlushAsync(CancellationToken.None));
        await Assert.ThrowsAnyAsync<IOException>(() => WriteAsync(stream));
    }

    /// <summary>A copy of its own for each write makes the garbage collector run over the whole heap.</summary>
    [Fact]
    public async Task Writes_of_64_KB_share_one_buffer()
    {
        await using var scene = await ChannelScene.CreateAsync();
        var (command, number) = await scene.StartAsync();
        var made = 0;
        Secret.Made = secret => made += secret.Length >= 64 * 1024 ? 1 : 0;

        for (var i = 0; i < 5; i++)
        {
            var writing = command.WriteAsync(new byte[64 * 1024], CancellationToken.None).AsTask();
            Assert.Equal(1 << 15, (await scene.ReadDataAsync(number)).Length);
            Assert.Equal(1 << 15, (await scene.ReadDataAsync(number)).Length);
            await writing.Bounded();
        }

        Assert.Equal(1, made);
    }

    private static Task WriteAsync(ChannelStream stream) =>
        stream.WriteAheadAsync(new byte[1 << 15], CancellationToken.None).AsTask();

    /// <summary>A channel the host has opened, without a send flow.</summary>
    private static (ChannelStream Stream, Channel Channel) OpenChannel(OpenLink open)
    {
        var channel = new ChannelTable(new SendLoop(open.Link)).Open(1 << 20, (_, _) => { });
        Assert.NotNull(channel.TakeShort());
        channel.Confirm(new ChannelOpenConfirmation(channel.Number, 5, 0, 1 << 15));
        return (new ChannelStream(channel), channel);
    }
}
