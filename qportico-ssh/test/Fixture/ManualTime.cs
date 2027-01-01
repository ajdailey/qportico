namespace QPortico.Ssh.Tests.Fixture;

/// <summary>
/// A clock that moves only when told; its timers fire within <see cref="Advance"/>. Other threads can
/// make timers and read it meanwhile.
/// </summary>
internal sealed class ManualTime : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly TaskCompletionSource _timerMade = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );
    private readonly List<(TimeSpan Left, TaskCompletionSource Set)> _waiting = [];
    private long _now;

    /// <summary>Ends when the first timer is made.</summary>
    internal Task TimerMade => _timerMade.Task;

    /// <summary>Ends once a timer is set to fire after exactly this time.</summary>
    internal Task DueIn(TimeSpan left)
    {
        lock (_lock)
        {
            var set = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_timers.Any(timer => timer.Left == left))
            {
                set.SetResult();
            }
            else
            {
                _waiting.Add((left, set));
            }
            return set.Task;
        }
    }

    private void Set(TimeSpan left)
    {
        lock (_lock)
        {
            foreach (var (_, set) in _waiting.Where(each => each.Left == left))
            {
                set.TrySetResult();
            }
        }
    }

    /// <summary>The time of day at the start; null for the system's own clock.</summary>
    internal DateTimeOffset? Start { get; init; }

    public override DateTimeOffset GetUtcNow() =>
        Start?.AddTicks(Interlocked.Read(ref _now)) ?? base.GetUtcNow();

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>Runs once, inside the next read of the clock: a moment no caller could hit.</summary>
    internal Action? NextRead { get; set; }

    public override long GetTimestamp()
    {
        if (NextRead is { } read)
        {
            NextRead = null;
            read();
        }
        return Interlocked.Read(ref _now);
    }

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        var timer = new ManualTimer(this, () => callback(state));
        lock (_lock)
        {
            _timers.Add(timer);
        }
        timer.Change(dueTime, period);
        _timerMade.TrySetResult();
        return timer;
    }

    internal void Advance(TimeSpan time)
    {
        Interlocked.Add(ref _now, time.Ticks);
        List<ManualTimer> timers;
        lock (_lock)
        {
            timers = [.. _timers];
        }
        foreach (var timer in timers)
        {
            timer.FireWhenDue();
        }
    }

    private sealed class ManualTimer(ManualTime time, Action callback) : ITimer
    {
        private long? _due;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _due =
                dueTime == Timeout.InfiniteTimeSpan
                    ? null
                    : Interlocked.Read(ref time._now) + dueTime.Ticks;
            time.Set(dueTime);
            return true;
        }

        internal TimeSpan? Left =>
            _due is { } due ? TimeSpan.FromTicks(due - Interlocked.Read(ref time._now)) : null;

        public void Dispose() => _due = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        internal void FireWhenDue()
        {
            if (_due <= time.GetTimestamp())
            {
                _due = null;
                callback();
            }
        }
    }
}
