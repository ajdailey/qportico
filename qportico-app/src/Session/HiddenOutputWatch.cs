using QPortico.Core.Concurrency;
using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>What keeps the output of a program from showing.</summary>
internal enum HiddenOutput
{
    /// <summary>Nothing, or not for long.</summary>
    None,

    /// <summary>A picture that has not ended.</summary>
    Picture,

    /// <summary>Another control string that has not ended.</summary>
    Text,
}

/// <summary>
/// Tells when one control string has hidden the output for <see cref="Delay"/>. Pictures that follow each
/// other are not one string, so an animation is not reported. Belongs to the session's worker.
/// </summary>
/// <param name="workers">Runs the wait.</param>
/// <param name="clock">Measures the time.</param>
/// <param name="wake">Wakes the session's worker; callable from any thread.</param>
/// <param name="changed">Takes each change, on the session's worker.</param>
internal sealed class HiddenOutputWatch(
    Workers workers,
    TimeProvider clock,
    Action wake,
    Action<HiddenOutput> changed
)
{
    /// <summary>The time a string may hide output before the user is told.</summary>
    internal static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    private HiddenOutput _told;
    private long _written;

    /// <summary>Where the string began, as a count of bytes. It tells one string from the next.</summary>
    private long _start;
    private long? _since;
    private bool _waiting;

    /// <summary>Counts output. Call it before <see cref="Observe"/>.</summary>
    /// <param name="bytes">The bytes the emulator interpreted.</param>
    internal void Wrote(long bytes) => _written += bytes;

    /// <summary>Looks at the emulator. Call it after each change.</summary>
    /// <param name="emulator">The emulator.</param>
    internal void Observe(ITerminalEmulator emulator)
    {
        var hidden = emulator.HiddenBytes;
        if (hidden == 0)
        {
            _since = null;
            Tell(HiddenOutput.None);
            return;
        }
        if (_since is null || _start != _written - hidden)
        {
            _start = _written - hidden;
            _since = clock.GetTimestamp();
        }
        var left = Delay - clock.GetElapsedTime(_since.Value);
        if (left > TimeSpan.Zero)
        {
            Tell(HiddenOutput.None);
            Wait(left);
            return;
        }
        Tell(emulator.ReceivingPicture ? HiddenOutput.Picture : HiddenOutput.Text);
    }

    private void Tell(HiddenOutput hidden)
    {
        if (hidden != _told)
        {
            _told = hidden;
            changed(hidden);
        }
    }

    private void Wait(TimeSpan time)
    {
        if (!Volatile.Read(ref _waiting))
        {
            Volatile.Write(ref _waiting, true);
            workers.TryStart("session-hidden-output", stop => WaitAsync(time, stop));
        }
    }

    private async Task WaitAsync(TimeSpan time, CancellationToken stop)
    {
        await Task.Delay(time, clock, stop);
        Volatile.Write(ref _waiting, false);
        wake();
    }
}
