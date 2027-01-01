namespace QPortico.Terminal.Tests;

/// <summary>A clock that stands still, or goes on when it is read.</summary>
internal sealed class ManualClock : TimeProvider
{
    private long _ticks;

    /// <summary>The time each look adds.</summary>
    internal TimeSpan PerRead { get; set; }

    /// <summary>The time the next look adds, after it.</summary>
    internal TimeSpan AfterNextRead { get; set; }

    /// <summary>Called by each look.</summary>
    internal Action? OnRead { get; set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        OnRead?.Invoke();
        var now = _ticks += PerRead.Ticks;
        _ticks += AfterNextRead.Ticks;
        AfterNextRead = default;
        return now;
    }
}
