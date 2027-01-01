using System.Net.Sockets;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

public sealed class WatchedDialTests
{
    /// <summary>
    /// The watch takes the only report of the reset. The relay would then read an end in order, and the host would take
    /// what it has for the whole.
    /// </summary>
    [Fact]
    public async Task A_program_that_resets_as_the_host_connects_resets_the_far_side()
    {
        using var near = new LateLink();
        using var far = new FakeLink();
        var place = new Place(near, new ManualTime(), CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() =>
            WatchedDial.RunAsync(place, endLeaves: false, _ => Task.FromResult<Link>(far)).Bounded()
        );

        Assert.True(far.WasAborted);
        await place.LeaveAsync(() => { });
    }

    /// <summary>
    /// The same with a real socket: the watch has taken the reset, and the host connects before it hears of it.
    /// </summary>
    [Fact]
    public async Task A_host_that_connects_after_the_reset_is_reset_too()
    {
        var (client, near) = await TunnelClient.PairAsync();
        using var _ = client;
        using var __ = near;
        using var far = new FakeLink();
        var place = new Place(near, new ManualTime(), CancellationToken.None);

        await Assert.ThrowsAsync<IOException>(() =>
            WatchedDial
                .RunAsync(place, endLeaves: false, async cancel =>
                {
                    client.Client.LingerState = new LingerOption(true, 0);
                    client.Client.Close();
                    await cancel.WaitAsync().Bounded();
                    return far;
                })
                .Bounded()
        );

        Assert.True(far.WasAborted);
        await place.LeaveAsync(() => { });
    }

    /// <summary>Its reset is seen just as the watch is told to stop.</summary>
    private sealed class LateLink() : Link(Stream.Null)
    {
        internal override async Task<FirstSign> FirstSignAsync(CancellationToken cancel)
        {
            await cancel.WaitAsync();
            return FirstSign.Gone;
        }

        internal override void EndWriting() { }
    }
}
