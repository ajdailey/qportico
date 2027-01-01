namespace QPortico.Ui.Tests;

/// <summary>A clock that the test moves.</summary>
internal sealed class StoppedClock : TimeProvider
{
    internal TimeSpan Now { get; set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Now.Ticks;
}
