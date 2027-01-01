using System.Net.Sockets;
using System.Security.Cryptography;
using QPortico.Ssh.Client.Channels;
using QPortico.Ssh.Client.Tunnels;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Tunnels;

/// <summary>How the two directions of a tunneled connection end.</summary>
public sealed class LinkRelayTests : IDisposable
{
    private readonly ManualTime _time = new();
    private readonly CancellationTokenSource _cancel = new();
    private readonly FakeLink _near = new();
    private readonly FakeLink _far = new();
    private readonly FakeLink _target = new();
    private readonly Place _place;
    private readonly Task _running;

    public LinkRelayTests()
    {
        _place = new Place(_near, _time, _cancel.Token);
        _running = LinkRelay.RunAsync(_place, _far, _time);
    }

    public void Dispose()
    {
        _near.Dispose();
        _far.Dispose();
        _target.Dispose();
        _cancel.Dispose();
    }

    /// <summary>However long the other direction stays quiet.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_end_leaves_the_other_direction_open(bool farFirst)
    {
        var (first, second) = farFirst ? (_far, _near) : (_near, _far);
        first.Send([1, 2]);
        first.End();
        await second.WritingEnded.Bounded();
        Assert.Equal([1, 2], second.Taken);
        await _time.DueIn(LinkRelay.DropLimit).Bounded();
        _time.Advance(TimeSpan.FromHours(1));

        second.Send([3]);
        second.End();

        await _running.Bounded();
        Assert.Equal([3], first.Taken);
        Assert.True(first.WritingEnded.IsCompleted);
        Assert.False(first.WasAborted || second.WasAborted);
    }

    /// <summary>
    /// With one packet in each write, the relay and the send flow wait for each other at every packet. A write that is
    /// longer than the buffer a channel keeps costs a pinned array.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_write_carries_two_packets_and_fits_the_buffer_of_a_channel(bool isFar)
    {
        Assert.InRange(LinkRelay.Part, 2 * Channel.MostData, SendSlot.Kept);
        var (from, to) = isFar ? (_far, _near) : (_near, _far);
        var data = RandomNumberGenerator.GetBytes(2 * Channel.MostData);

        from.Send(data);
        _near.End();
        _far.End();

        await _running.Bounded();
        Assert.Equal(data, to.Taken);
        Assert.Equal(1, to.Writes);
    }

    /// <summary>The end of the relay disposes the links, which would drop data that is not out.</summary>
    [Fact]
    public async Task The_end_waits_for_the_last_data()
    {
        var flushing = _far.HoldFlush();
        _far.End();
        _near.Send([1]);
        _near.End();
        await flushing.Bounded();
        await _near.WritingEnded.Bounded();
        Assert.False(_running.IsCompleted || _far.WritingEnded.IsCompleted);

        _far.ReleaseFlush();

        await _running.Bounded();
        Assert.True(_far.WritingEnded.IsCompleted);
        Assert.False(_far.WasAborted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_side_that_fails_aborts_both(bool isFar)
    {
        var (gone, other) = isFar ? (_far, _near) : (_near, _far);
        gone.Send([1]);

        gone.End(new IOException("mock", new SocketException()));

        await _running.Bounded();
        Assert.True(gone.WasAborted && other.WasAborted);
        Assert.False(other.WritingEnded.IsCompleted);
        Assert.Equal([1], other.Taken);
    }

    /// <summary>A server that answers and closes while the client still sends.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_last_data_of_a_side_that_takes_no_more_arrives(bool isFar)
    {
        var (closed, other) = isFar ? (_far, _near) : (_near, _far);
        closed.RefuseData();
        for (var i = 0; i < 100; i++)
        {
            // Read on: a client that cannot get rid of its data does not read the answer.
            other.Send(new byte[1_000]);
        }
        await other.AllReadAsync();

        closed.Send([1, 2, 3]);
        closed.End();
        await other.WritingEnded.Bounded();
        Assert.False(other.WasAborted || other.Disposed.IsCompleted);
        other.Send([9]);
        other.End();

        await _running.Bounded();
        Assert.Equal([1, 2, 3], other.Taken);
        Assert.Empty(closed.Taken);
        Assert.False(other.WasAborted || closed.WasAborted);
    }

    /// <summary>
    /// A write that took the report of a reset or of a silent network leaves the read an end in order. Data from before the reset still
    /// arrives. A side that ended in order before it broke gives another error.
    /// </summary>
    [Theory]
    [InlineData(SocketError.ConnectionReset, true)]
    [InlineData(SocketError.TimedOut, true)]
    [InlineData(SocketError.HostUnreachable, true)]
    [InlineData(SocketError.Shutdown, false)]
    public async Task A_failure_that_a_write_was_told_of_aborts_the_other_side(
        SocketError failure,
        bool aborts
    )
    {
        _near.RefuseData(new IOException("mock", new SocketException((int)failure)));
        var flushing = _far.HoldFlush();
        _far.Send([1]);
        await Wait.Until(() => _place.IsHalfClosed);

        _near.Send([2]);
        _near.End();
        await flushing.Bounded();
        Assert.False(_far.WasAborted);
        _far.ReleaseFlush();
        await (aborts ? _far.Disposed : _far.WritingEnded).Bounded();
        _far.End();

        await _running.Bounded();
        Assert.Equal([2], _far.Taken);
        Assert.Equal(aborts, _far.WasAborted);
        Assert.Equal(aborts, !_far.WritingEnded.IsCompleted);
    }

    /// <summary>The read can see the end before the write has told of the reset.</summary>
    [Fact]
    public async Task The_end_waits_for_a_write_that_may_tell_of_a_reset()
    {
        _near.HoldData();
        _near.RefuseData(
            new IOException("mock", new SocketException((int)SocketError.ConnectionReset))
        );
        _far.Send([1]);
        await Wait.Until(() => _place.SilentSince is not null);
        _near.End();
        await _time.DueIn(LinkRelay.FailureLimit).Bounded();
        Assert.False(_far.WasAborted || _far.WritingEnded.IsCompleted);

        _near.ReleaseData();

        await _running.Bounded();
        Assert.True(_far.WasAborted);
        Assert.False(_far.WritingEnded.IsCompleted);
    }

    /// <summary>A program that has ended its data and is slow to read.</summary>
    [Fact]
    public async Task The_end_waits_for_a_slow_write_for_a_limited_time()
    {
        _near.HoldData();
        _far.Send([1]);
        await Wait.Until(() => _place.SilentSince is not null);
        _near.End();
        await _time.DueIn(LinkRelay.FailureLimit).Bounded();

        _time.Advance(LinkRelay.FailureLimit);

        await _far.WritingEnded.Bounded();
        _near.ReleaseData();
        _far.End();
        await _running.Bounded();
        Assert.Equal([1], _near.Taken);
        Assert.False(_near.WasAborted || _far.WasAborted);
    }

    /// <summary>A reset of a real socket. The relay does not read it while the reset comes.</summary>
    [Fact]
    public async Task A_program_whose_reset_goes_to_a_write_aborts_the_far_side()
    {
        var (client, near) = await TunnelClient.PairAsync();
        using var _ = client;
        using var __ = near;
        _target.HoldData();
        var place = new Place(near, _time, _cancel.Token);
        var running = LinkRelay.RunAsync(place, _target, _time);
        await client.GetStream().WriteAsync(new byte[] { 1 }, CancellationToken.None);
        await Wait.Until(() => place.SilentSince is not null);

        client.Client.LingerState = new LingerOption(true, 0);
        client.Client.Close();
        await Wait.Until(() =>
        {
            _target.TrySend([2]);
            return place.IsHalfClosed;
        });
        _target.ReleaseData();

        await running.Bounded();
        Assert.Equal([1], _target.Taken);
        Assert.True(_target.WasAborted);
        Assert.False(_target.WritingEnded.IsCompleted);
    }

    /// <summary>What is dropped is no use of the connection.</summary>
    [Fact]
    public async Task A_side_that_takes_no_more_makes_the_connection_half_closed()
    {
        _near.Send([1]);
        await Wait.Until(() => _far.Taken.Length == 1 && _place.SilentSince is null);
        _far.RefuseData();
        _near.Send([2]);
        await Wait.Until(() => _place.SilentSince == 0);
        _time.Advance(TimeSpan.FromHours(1));

        _near.Send([3]);
        await _near.AllReadAsync();
        _far.Send([4]);
        await Wait.Until(() => _place.SilentSince == TimeSpan.FromHours(1).Ticks);

        await _cancel.CancelAsync();
        await _running.Bounded();
    }

    /// <summary>Nobody reads the side whose data waits, so its end goes unseen.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_write_that_waits_is_silence_from_its_start(bool isFar)
    {
        var (stuck, other) = isFar ? (_far, _near) : (_near, _far);
        _time.Advance(TimeSpan.FromMinutes(1));
        stuck.HoldData();
        other.Send([1]);
        await Wait.Until(() => _place.SilentSince == TimeSpan.FromMinutes(1).Ticks);
        Assert.False(_place.IsHalfClosed);
        _time.Advance(TimeSpan.FromMinutes(1));

        // Data the other way is a sign of life.
        stuck.Send([2]);
        await Wait.Until(() => _place.SilentSince == TimeSpan.FromMinutes(2).Ticks);

        await _cancel.CancelAsync();
        await _running.Bounded();
        Assert.True(_near.WasAborted && _far.WasAborted);
    }

    [Fact]
    public async Task Data_is_dropped_for_a_limited_time()
    {
        // Only the time after the end counts.
        _time.Advance(TimeSpan.FromHours(1));
        _far.RefuseData();
        _near.Send([1]);
        await _near.AllReadAsync();
        _far.End();
        await _time.DueIn(LinkRelay.DropLimit).Bounded();
        _near.Send([1]);
        Assert.False(_running.IsCompleted);

        _time.Advance(LinkRelay.DropLimit);

        await _running.Bounded();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancel_ends_the_direction_that_is_left(bool isFar)
    {
        var (ended, open) = isFar ? (_far, _near) : (_near, _far);
        ended.End();
        await open.WritingEnded.Bounded();

        await _cancel.CancelAsync();

        await _running.Bounded();
        Assert.True(open.WasAborted);
    }

    /// <summary>One direction waits for data, the other for a side that takes none.</summary>
    [Fact]
    public async Task A_cancel_aborts_both_sides()
    {
        _far.HoldData();
        _near.Send([1]);
        await _near.AllReadAsync();

        await _cancel.CancelAsync();

        await _running.Bounded();
        Assert.True(_near.WasAborted && _far.WasAborted);
    }
}
