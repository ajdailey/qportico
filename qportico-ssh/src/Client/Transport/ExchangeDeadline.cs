namespace QPortico.Ssh.Client.Transport;

/// <summary>
/// The time a key exchange after the first one may take: without progress, and in all. The first belongs
/// to the login, whose own limit stands still while the user decides on the host's key. The time without
/// progress runs from <see cref="Handed"/>, the time in all from <see cref="Start"/>.
/// </summary>
/// <param name="time">Its clock.</param>
/// <param name="passed">
/// Called once, from a thread of the clock, when the time is up. It must end every wait of both flows.
/// </param>
internal sealed class ExchangeDeadline(TimeProvider time, Action passed) : IDisposable
{
    /// <summary>The time without progress.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The time in all: a host that sends a byte now and then would hold back our messages for good.
    /// </summary>
    internal static readonly TimeSpan MostTime = TimeSpan.FromMinutes(5);

    /// <summary>Stand in the place of an exchange that took too long, for good.</summary>
    private static readonly Run _stalled = new(0);
    private static readonly Run _tooLong = new(0);

    /// <summary>
    /// The exchange that runs. Each has its own object, so a timer that fires late cannot end the
    /// next one.
    /// </summary>
    private Run? _run;

    /// <summary>Whether an exchange runs that has not taken too long.</summary>
    internal bool Runs => Volatile.Read(ref _run) is { } run && !IsOver(run);

    /// <summary>The limit that an exchange went over; null when none did.</summary>
    internal TimeSpan? Passed
    {
        get
        {
            var run = Volatile.Read(ref _run);
            return run == _stalled ? Limit
                : run == _tooLong ? MostTime
                : null;
        }
    }

    /// <summary>Starts the time, or lets it go on: both flows can start the same exchange.</summary>
    internal void Start()
    {
        var run = new Run(time.GetTimestamp());
        if (Interlocked.CompareExchange(ref _run, run, null) is null)
        {
            run.Timer = time.CreateTimer(Expire, run, MostTime, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// The system has taken our <c>KEXINIT</c>. Before that, the host may still be reading what we sent
    /// earlier, and only the time in all counts.
    /// </summary>
    internal void Handed()
    {
        if (Volatile.Read(ref _run) is { } run && !IsOver(run))
        {
            run.IsHanded = true;
            Restart();
        }
    }

    /// <summary>
    /// The host has made progress, so the time without it starts again, up to the end of the time in
    /// all. Does nothing before <see cref="Handed"/>.
    /// </summary>
    internal void Restart()
    {
        if (Volatile.Read(ref _run) is { IsHanded: true } run && !IsOver(run))
        {
            var left = MostTime - time.GetElapsedTime(run.Start);
            run.IsLast = left < Limit;
            var next = run.IsLast ? left : Limit;
            // No timer yet: the other flow is just about to make it, with the time in all.
            run.Timer?.Change(
                next > TimeSpan.Zero ? next : TimeSpan.Zero,
                Timeout.InfiniteTimeSpan
            );
        }
    }

    /// <summary>Ends the time: the exchange is complete.</summary>
    internal void Stop()
    {
        if (
            Volatile.Read(ref _run) is { } run
            && !IsOver(run)
            && Interlocked.CompareExchange(ref _run, null, run) == run
        )
        {
            run.Timer?.Dispose();
        }
    }

    public void Dispose() => Stop();

    private void Expire(object? state)
    {
        var run = (Run)state!;
        var over = run.IsLast ? _tooLong : _stalled;
        if (Interlocked.CompareExchange(ref _run, over, run) == run)
        {
            run.Timer?.Dispose();
            passed();
        }
    }

    private static bool IsOver(Run run) => run == _stalled || run == _tooLong;

    /// <param name="start">When it started, as a time stamp of the clock.</param>
    private sealed class Run(long start)
    {
        internal long Start { get; } = start;

        /// <summary>Whether the timer stands for the end of the time in all.</summary>
        internal bool IsLast { get; set; } = true;

        /// <summary>Whether our <c>KEXINIT</c> is out.</summary>
        internal bool IsHanded
        {
            get => Volatile.Read(ref _isHanded);
            set => Volatile.Write(ref _isHanded, value);
        }

        private bool _isHanded;

        internal ITimer? Timer { get; set; }
    }
}
