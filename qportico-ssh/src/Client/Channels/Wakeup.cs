namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// Wakes one flow that waits. Calls while it does not wait count as one. After each wait the flow looks at
/// everything it waits for, because a call can be older than the last look.
/// </summary>
#pragma warning disable CA1001 // The semaphore holds nothing of the system, and a call can come late.
internal sealed class Wakeup
#pragma warning restore CA1001
{
    private readonly SemaphoreSlim _calls = new(0, 1);
    private int _called;

    /// <summary>Wakes the flow, or keeps its next wait from waiting. For any thread.</summary>
    internal void Set()
    {
        if (Interlocked.Exchange(ref _called, 1) == 0)
        {
            _calls.Release();
        }
    }

    /// <summary>Waits for a call. A cancel leaves the call for the next wait.</summary>
    internal async ValueTask WaitAsync(CancellationToken cancel)
    {
        await _calls.WaitAsync(cancel).ConfigureAwait(false);
        Interlocked.Exchange(ref _called, 0);
    }
}
