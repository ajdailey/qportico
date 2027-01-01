namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Measures the time a login takes and stands still while the user answers or a key is unlocked. The
/// library's own timeout cannot pause for a passphrase or a signer, so it is not used.
/// </summary>
internal sealed class LoginTimer : IDisposable
{
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _expiry;
    private readonly CancellationTokenSource _either;
    private TimeSpan _left;
    private long _since;

    internal LoginTimer(TimeSpan timeout, TimeProvider time, CancellationToken cancel)
    {
        _time = time;
        Limit = _left = timeout;
        _since = time.GetTimestamp();
        _expiry = new CancellationTokenSource(timeout, time);
        _either = CancellationTokenSource.CreateLinkedTokenSource(_expiry.Token, cancel);
    }

    /// <summary>The time there was at the start.</summary>
    internal TimeSpan Limit { get; }

    /// <summary>Canceled when the time is up or the caller cancels.</summary>
    internal CancellationToken Token => _either.Token;

    /// <summary>The time left while the clock runs; zero when it is up.</summary>
    internal TimeSpan Left
    {
        get
        {
            var left = _left - _time.GetElapsedTime(_since);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>The time of day, for the validity of certificates.</summary>
    internal DateTimeOffset Now => _time.GetUtcNow();

    internal bool Expired => _expiry.IsCancellationRequested;

    /// <summary>
    /// Asks the user. The caller's cancel ends the wait even when the question ignores it; an answer that
    /// still comes is disposed.
    /// </summary>
    internal ValueTask<T> PauseAsync<T>(Func<CancellationToken, ValueTask<T>> question) =>
        PauseUntilAsync(question, CancellationToken.None);

    /// <summary>The same with a token that ends this question alone.</summary>
    internal async ValueTask<T> PauseUntilAsync<T>(
        Func<CancellationToken, ValueTask<T>> question,
        CancellationToken stop
    )
    {
        Stop();
        try
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(Token, stop);
            return await AskAsync(question, both.Token).ConfigureAwait(false);
        }
        finally
        {
            Resume();
        }
    }

    /// <summary>
    /// Asks the user while the clock goes on, or stands still already. A cancel ends the wait as in
    /// <see cref="PauseAsync"/>.
    /// </summary>
    internal static async ValueTask<T> AskAsync<T>(
        Func<CancellationToken, ValueTask<T>> question,
        CancellationToken cancel
    )
    {
        var answer = question(cancel).AsTask();
        try
        {
            return await answer.WaitAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _ = DisposeLateAsync(answer);
            throw;
        }
    }

    /// <summary>
    /// Stands still while something with a clock of its own runs, such as the login on a jump host. It waits for the
    /// end of the work, also after a cancel, so that nothing is left behind.
    /// </summary>
    /// <param name="work">Must end when <see cref="Token"/> is canceled.</param>
    internal async Task<T> StandStillAsync<T>(Func<Task<T>> work)
    {
        Stop();
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            Resume();
        }
    }

    /// <summary>Runs work whose time does not depend on the host, such as unlocking a key.</summary>
    internal T Pause<T>(Func<T> work)
    {
        Stop();
        try
        {
            return work();
        }
        finally
        {
            Resume();
        }
    }

    private static async Task DisposeLateAsync<T>(Task<T> answer)
    {
        try
        {
            var late = await answer.ConfigureAwait(false);
            (late as IDisposable)?.Dispose();
            foreach (var each in late as IEnumerable<IDisposable> ?? [])
            {
                each.Dispose();
            }
        }
        catch (Exception)
        {
            // The login has ended, so no one is left to tell.
        }
    }

    private void Stop()
    {
        _left -= _time.GetElapsedTime(_since);
        _expiry.CancelAfter(Timeout.InfiniteTimeSpan);
        Token.ThrowIfCancellationRequested();
    }

    private void Resume()
    {
        _since = _time.GetTimestamp();
        _expiry.CancelAfter(_left > TimeSpan.Zero ? _left : TimeSpan.Zero);
    }

    public void Dispose()
    {
        _either.Dispose();
        _expiry.Dispose();
    }
}
