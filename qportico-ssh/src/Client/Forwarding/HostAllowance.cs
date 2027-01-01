namespace QPortico.Ssh.Client.Forwarding;

/// <summary>
/// How often a host may do something: a number at once, which comes back with time. Callable from any thread.
/// </summary>
/// <param name="most">The number at once.</param>
/// <param name="each">The time one takes to come back.</param>
/// <param name="time">The clock.</param>
internal sealed class HostAllowance(int most, TimeSpan each, TimeProvider time)
{
    private readonly Lock _lock = new();
    private long _since = time.GetTimestamp();
    private int _left = most;

    /// <summary>The number at once.</summary>
    internal int Most { get; } = most;

    /// <summary>Takes one.</summary>
    /// <param name="spared">How many have to stay for others.</param>
    /// <returns>Whether there was one.</returns>
    internal bool TryTake(int spared = 0)
    {
        lock (_lock)
        {
            var back = (long)(time.GetElapsedTime(_since) / each);
            if (_left + back >= Most)
            {
                _left = Most;
                _since = time.GetTimestamp();
            }
            else
            {
                _left += (int)back;
                // The rest of the time counts for the next one.
                _since += back * each.Ticks * time.TimestampFrequency / TimeSpan.TicksPerSecond;
            }
            if (_left <= spared)
            {
                return false;
            }
            _left--;
            return true;
        }
    }
}
