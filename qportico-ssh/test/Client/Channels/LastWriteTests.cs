using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Channels;

/// <summary>
/// The end of a channel while a packet of a write is under way: the host has it, and the client does not know that
/// yet.
/// </summary>
public sealed class LastWriteTests
{
    /// <summary>A shell gets "exit" and closes at once.</summary>
    [Fact]
    public async Task A_write_that_is_out_succeeds_when_the_host_closes_at_once()
    {
        await using var held = await HeldWrite.StartAsync(size: 4);

        await held.CloseByHostAsync();
        Assert.False(held.Writing.IsCompleted);
        held.Stream.Release();

        await held.Writing.Bounded();
        await Assert.ThrowsAsync<IOException>(() => held.WriteAsync(1));
    }

    [Fact]
    public async Task A_write_with_a_part_not_taken_fails_when_the_host_closes()
    {
        await using var held = await HeldWrite.StartAsync(size: 5);

        await held.CloseByHostAsync();

        await Assert.ThrowsAsync<IOException>(() => held.Writing.Bounded());
        held.Stream.Release();
    }

    /// <summary>It was not taken, so the end of the one before it is not its own.</summary>
    [Fact]
    public async Task A_write_behind_the_last_one_fails()
    {
        await using var held = await HeldWrite.StartAsync(size: 4);
        var second = held.WriteAsync(1);

        await held.CloseByHostAsync();
        held.Stream.Release();

        await held.Writing.Bounded();
        await Assert.ThrowsAsync<IOException>(() => second.Bounded());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Our_own_dispose_ends_the_write_at_once(bool hostClosed)
    {
        await using var held = await HeldWrite.StartAsync(size: 4);
        await held.CloseByHostAsync(hostClosed);

        await held.Command.DisposeAsync();

        await Assert.ThrowsAsync<IOException>(() => held.Writing.Bounded());
        held.Stream.Release();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_connection_ends_the_write_at_once(bool hostClosed)
    {
        await using var held = await HeldWrite.StartAsync(size: 4);
        await held.CloseByHostAsync(hostClosed);

        held.Scene.Host.HangUp();

        var failure = await Record.ExceptionAsync(() => held.Writing.Bounded());
        Assert.IsAssignableFrom<IOException>(failure);
        held.Stream.Release();
    }

    /// <summary>The system refuses the last packet: nobody knows whether the host got any of it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_packet_that_fails_does_not_end_the_write_as_sent(bool hostClosed)
    {
        await using var held = await HeldWrite.StartAsync(size: 4);
        await held.CloseByHostAsync(hostClosed);

        held.Stream.Release(new IOException("mock"));

        var failure = await Record.ExceptionAsync(() => held.Writing.Bounded());
        Assert.IsAssignableFrom<IOException>(failure);
    }

    /// <summary>A command whose write has its first packet, of at most 4 bytes, under way.</summary>
    private sealed class HeldWrite(
        ChannelScene scene,
        HeldStream stream,
        ISshCommand command,
        uint number
    ) : IAsyncDisposable
    {
        internal ChannelScene Scene => scene;

        internal HeldStream Stream => stream;

        internal ISshCommand Command => command;

        internal required Task Writing { get; init; }

        internal static async Task<HeldWrite> StartAsync(int size)
        {
            HeldStream? stream = null;
#pragma warning disable CA2000 // The result owns it.
            var scene = await ChannelScene.CreateAsync(wrap: near => stream = new HeldStream(near));
#pragma warning restore CA2000
            var (command, number) = await scene.StartAsync(most: 4);
            var isOut = stream!.HoldNext();
            var writing = command.WriteAsync(new byte[size], CancellationToken.None).AsTask();
            await isOut.Bounded();
            Assert.Equal(new byte[4], await scene.ReadDataAsync(number));
            return new HeldWrite(scene, stream, command, number) { Writing = writing };
        }

        internal Task WriteAsync(int size) =>
            command.WriteAsync(new byte[size], CancellationToken.None).AsTask();

        /// <summary>Returns once the client has seen that the host closed.</summary>
        internal async Task CloseByHostAsync(bool closes = true)
        {
            if (closes)
            {
                await scene.SendAsync(MessageType.ChannelClose, number);
                await command.WaitForExitAsync(CancellationToken.None).Bounded();
            }
        }

        public async ValueTask DisposeAsync()
        {
            stream.Release();
            await scene.DisposeAsync();
        }
    }
}
