using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Login;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Forwarding;

/// <summary>
/// Asks the user about each signature for a host, one question at a time, and keeps the host from wearing the user
/// down. Callable from any thread.
/// </summary>
/// <param name="questions">Asks the user.</param>
/// <param name="time">The clock.</param>
/// <param name="log">Learns what the user decided. The host causes few lines: each one needs a question.</param>
internal sealed class AgentPermission(ISshQuestions questions, TimeProvider time, IClientLog log)
    : IDisposable
{
    /// <summary>The time for an answer.</summary>
    internal static readonly TimeSpan AnswerLimit = TimeSpan.FromMinutes(2);

    /// <summary>The time without questions after <see cref="MostRefusals"/>.</summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromMinutes(5);

    /// <summary>The questions in a row without a yes before the user is left alone.</summary>
    internal const int MostRefusals = 3;

    /// <summary>
    /// The time without a question after one that ended without an answer of the user. A host could otherwise put
    /// another question in the place of the one the user has just read, and it would look nearly the same. The
    /// time can pass while the user looks elsewhere, so the next question also says that it is a new one.
    /// </summary>
    internal static readonly TimeSpan Gap = TimeSpan.FromSeconds(3);

    /// <summary>The requests that wait behind the open question.</summary>
    internal const int MostWaiting = 4;

    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _turn = new(1, 1);
    private int _here;

    /// <summary>When the last question ended, if the user has not answered it. Changes only in turn.</summary>
    private long? _goneAt;

    private int _refusals;

    /// <summary>Open until the pause ends. Whoever takes it out of here ends and frees it.</summary>
    private CancellationTokenSource? _pause;

    /// <summary>Whether nobody is asked at the moment, so that everything is refused.</summary>
    internal bool Rests
    {
        get
        {
            lock (_lock)
            {
                return _pause is { IsCancellationRequested: false };
            }
        }
    }

    /// <summary>Asks. A question that ends without an answer counts as refused, whoever ended it.</summary>
    /// <returns>Whether the user said yes.</returns>
    /// <exception cref="OperationCanceledException">Nobody waits any more.</exception>
    internal async Task<bool> AskAsync(SshAgentUse use, CancellationToken cancel)
    {
        lock (_lock)
        {
            if (_here > MostWaiting)
            {
                return false;
            }
            _here++;
        }
        try
        {
            await _turn.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                return !Rests && await AskNowAsync(use, cancel).ConfigureAwait(false);
            }
            finally
            {
                _turn.Release();
            }
        }
        finally
        {
            lock (_lock)
            {
                _here--;
            }
        }
    }

    private async Task<bool> AskNowAsync(SshAgentUse use, CancellationToken cancel)
    {
        if (_goneAt is { } since && Gap - time.GetElapsedTime(since) is { Ticks: > 0 } left)
        {
            await Task.Delay(left, time, cancel).ConfigureAwait(false);
        }
        var shown = use with { IsAfterUnanswered = _goneAt is not null };
        var isAllowed = false;
        var isAnswered = false;
        using var limit = new CancellationTokenSource(AnswerLimit, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancel);
        try
        {
            isAllowed = await LoginTimer
                .AskAsync(stop => questions.AllowAgentUseAsync(shown, stop), either.Token)
                .ConfigureAwait(false);
            isAnswered = true;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            log.Information("Nobody answered a question about the agent");
        }
        finally
        {
            _goneAt = isAnswered ? null : time.GetTimestamp();
            Note(isAllowed);
        }
        log.Information(
            $"{(isAllowed ? "Allowed" : "Refused")} the host a signature with {use.Key.Fingerprint}"
        );
        return isAllowed;
    }

    /// <summary>Only a yes ends the row, so after a rest one more refusal starts the next one.</summary>
    private void Note(bool isAllowed)
    {
        lock (_lock)
        {
            _refusals = isAllowed ? 0 : _refusals + 1;
            if (_refusals < MostRefusals)
            {
                return;
            }
        }
#pragma warning disable CA2000 // End disposes it, once it is taken out of the field.
        var pause = new CancellationTokenSource(Rest, time);
#pragma warning restore CA2000
        End(Exchange(pause));
        log.Warning(
            $"The host gets no signature of the agent for {Rest.TotalMinutes} minutes, after "
                + $"{MostRefusals} refusals in a row"
        );
        questions.WarnAgentPaused(new SshAgentPause(Rest, () => Resume(pause), pause.Token));
    }

    /// <summary>The user wants to be asked again.</summary>
    private void Resume(CancellationTokenSource pause)
    {
        lock (_lock)
        {
            if (_pause != pause)
            {
                return;
            }
            _pause = null;
            _refusals = 0;
        }
        End(pause);
        log.Information("The user allows questions about the agent again");
    }

    private CancellationTokenSource? Exchange(CancellationTokenSource? pause)
    {
        lock (_lock)
        {
            (var before, _pause) = (_pause, pause);
            return before;
        }
    }

    private static void End(CancellationTokenSource? pause)
    {
        pause?.Cancel();
        pause?.Dispose();
    }

    public void Dispose()
    {
        End(Exchange(null));
        _turn.Dispose();
    }
}
