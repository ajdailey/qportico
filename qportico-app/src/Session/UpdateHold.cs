using QPortico.Core.Concurrency;
using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>
/// Holds the frames back while the program is in the middle of a screen update it marked, for at
/// most <see cref="Longest"/>. Belongs to the session's worker.
/// </summary>
/// <param name="workers">Runs the wait.</param>
/// <param name="clock">Measures the time.</param>
/// <param name="wake">Wakes the session's worker; callable from any thread.</param>
internal sealed class UpdateHold(Workers workers, TimeProvider clock, Action wake)
{
    /// <summary>The longest time without a frame.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(150);

    private long? _since;
    private bool _waiting;

    /// <summary>
    /// Notes whether an update is open. Call it after each change. Updates that follow each other
    /// within one change count as one, so they hold no frame longer than a single one.
    /// </summary>
    internal void Observe(ITerminalEmulator emulator) =>
        _since = emulator.Updating ? _since ?? clock.GetTimestamp() : null;

    /// <summary>
    /// Returns true when a frame may be captured now, and ends an update that took too long.
    /// Otherwise the session's worker is woken once the time is over.
    /// </summary>
    internal bool Allows(ITerminalEmulator emulator)
    {
        if (_since is not { } since)
        {
            return true;
        }
        var left = Longest - clock.GetElapsedTime(since);
        if (left <= TimeSpan.Zero)
        {
            emulator.EndUpdate();
            _since = null;
            return true;
        }
        if (!Volatile.Read(ref _waiting))
        {
            Volatile.Write(ref _waiting, true);
            workers.TryStart("session-update", stop => WaitAsync(left, stop));
        }
        return false;
    }

    private async Task WaitAsync(TimeSpan time, CancellationToken stop)
    {
        await Task.Delay(time, clock, stop);
        Volatile.Write(ref _waiting, false);
        wake();
    }
}
