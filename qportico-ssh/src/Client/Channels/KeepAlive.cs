using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Channels;

/// <summary>
/// Notices a host that is gone. It looks once in each interval, and never waits for the send flow, which
/// such a host can hold up.
/// </summary>
/// <remarks>
/// Two signs count, and the connection ends at the fourth look in a row that finds one:
/// <list type="bullet">
/// <item>Nothing has arrived since the last look. The host is then asked for an answer.</item>
/// <item>The same write waits as at the last look: a host that sends but never reads. Messages that a key
/// exchange holds back do not count; it has a time limit of its own.</item>
/// </list>
/// </remarks>
/// <param name="link">The connection.</param>
/// <param name="requests">Asks the host.</param>
/// <param name="interval">The pause between two looks; none are made when it is not above zero.</param>
/// <param name="time">The clock.</param>
internal sealed class KeepAlive(
    MessageLink link,
    GlobalRequests requests,
    TimeSpan interval,
    TimeProvider time
)
{
    /// <summary>The looks in a row that find a sign and are still forgiven.</summary>
    internal const int MostMissed = 3;

    /// <summary>The system's timers take no more than 49 days.</summary>
    private static readonly TimeSpan _longest = TimeSpan.FromDays(1);

    /// <summary>Looks until it is stopped.</summary>
    /// <exception cref="SshException">The host is gone.</exception>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    internal async Task RunAsync(CancellationToken stop)
    {
        if (interval <= TimeSpan.Zero)
        {
            return;
        }
        var pause = interval < _longest ? interval : _longest;
        var (received, writes, missed) = (link.Received, link.Writes, 0);
        while (true)
        {
            await Task.Delay(pause, time, stop).ConfigureAwait(false);
            var (receivedNow, writesNow) = (link.Received, link.Writes);
            var isSilent = receivedNow == received;
            var isStuck = writesNow == writes && writes % 2 == 1;
            (received, writes) = (receivedNow, writesNow);
            missed = isSilent || isStuck ? missed + 1 : 0;
            if (missed > MostMissed)
            {
                throw new SshException(
                    SshFailure.ConnectionLost,
                    isSilent
                        ? "The host has stopped answering."
                        : "The host has stopped reading what is sent to it."
                );
            }
            if (isSilent)
            {
                requests.AskForLife();
            }
        }
    }
}
