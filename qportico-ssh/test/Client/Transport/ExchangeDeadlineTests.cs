using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Tests.Client.Transport;

public sealed class ExchangeDeadlineTests
{
    /// <summary>
    /// A timer can fire although it was disposed, when its call was already on its way. It belongs to
    /// an exchange that is complete, and must not end the one after it.
    /// </summary>
    [Fact]
    public void A_late_timer_does_not_end_the_next_exchange()
    {
        var time = new LateTime();
        var passed = 0;
        using var deadline = new ExchangeDeadline(time, () => passed++);
        deadline.Start();
        deadline.Stop();

        time.Calls[0]();
        Assert.Null(deadline.Passed);
        deadline.Start();
        deadline.Handed();
        time.Calls[0]();

        Assert.Null(deadline.Passed);
        Assert.True(deadline.Runs);
        Assert.Equal(0, passed);
        time.Calls[1]();
        time.Calls[1]();
        Assert.Equal(ExchangeDeadline.Limit, deadline.Passed);
        Assert.False(deadline.Runs);
        Assert.Equal(1, passed);
    }

    /// <summary>The host can still be reading what we sent before our <c>KEXINIT</c>.</summary>
    [Fact]
    public void Until_our_KEXINIT_is_out_only_the_time_in_all_counts()
    {
        var time = new LateTime();
        using var deadline = new ExchangeDeadline(time, () => { });
        deadline.Handed();
        Assert.False(deadline.Runs);
        deadline.Start();
        Assert.Equal(ExchangeDeadline.MostTime, time.Due);
        time.Now = TimeSpan.FromSeconds(270);
        deadline.Restart();
        Assert.Equal(ExchangeDeadline.MostTime, time.Due);

        deadline.Handed();

        Assert.Equal(TimeSpan.FromSeconds(30), time.Due);
        time.Calls[0]();
        Assert.Equal(ExchangeDeadline.MostTime, deadline.Passed);
    }

    /// <summary>A timer can also fire late, and data can arrive in between.</summary>
    [Fact]
    public void Progress_after_the_time_in_all_leaves_no_more_time()
    {
        var time = new LateTime();
        using var deadline = new ExchangeDeadline(time, () => { });
        deadline.Start();
        deadline.Handed();
        time.Now = ExchangeDeadline.MostTime + TimeSpan.FromSeconds(1);

        deadline.Restart();

        Assert.Equal(TimeSpan.Zero, time.Due);
        time.Calls[0]();
        Assert.Equal(ExchangeDeadline.MostTime, deadline.Passed);
        Assert.False(deadline.Runs);
    }

    /// <summary>Its timers fire when the test says so, disposed or not.</summary>
    private sealed class LateTime : TimeProvider
    {
        internal List<Action> Calls { get; } = [];

        internal TimeSpan Now { get; set; }

        /// <summary>The time a timer was last set to.</summary>
        internal TimeSpan? Due { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;

        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        )
        {
            Calls.Add(() => callback(state));
            Due = dueTime;
            return new Timer(this);
        }

        private sealed class Timer(LateTime time) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                time.Due = dueTime;
                return true;
            }

            public void Dispose() { }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
