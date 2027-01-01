using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// Unlocks a key on a worker. A cancel ends the wait at once. The worker ends its own work a little later,
/// and clears the passphrase and what it has only then.
/// </summary>
internal static class KeyUnlock
{
    /// <summary>Unlocks a key.</summary>
    /// <param name="locked">The key.</param>
    /// <param name="passphrase">Belongs to this call from now on, which clears it.</param>
    /// <param name="workers">Runs the work.</param>
    /// <param name="ring">Owns the unlocked key.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <exception cref="OperationCanceledException">Canceled, or the program is closing.</exception>
    /// <exception cref="Exception">See <see cref="LockedKey.Unlock"/>.</exception>
    internal static async Task<PrivateKey> RunAsync(
        LockedKey locked,
        Secret passphrase,
        Workers workers,
        KeyRing ring,
        CancellationToken cancel
    )
    {
        var done = new TaskCompletionSource<PrivateKey>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        // Made here: once the wait has ended, the caller may dispose the source of its token.
#pragma warning disable CA2000 // The worker disposes it, or the lines below.
        CancellationTokenSource ended;
        try
        {
            ended = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        }
        catch
        {
            passphrase.Dispose();
            throw;
        }
#pragma warning restore CA2000
        if (!workers.TryStart("unlock-key", RunWorkerAsync))
        {
            passphrase.Dispose();
            ended.Dispose();
            throw new OperationCanceledException("The program is closing.");
        }
        return await done.Task.WaitAsync(cancel).ConfigureAwait(false);

        async Task RunWorkerAsync(CancellationToken closing)
        {
            using (ended)
            using (passphrase)
            {
                await using var registration = closing.Register(ended.Cancel).ConfigureAwait(false);
                try
                {
                    var key = locked.Unlock(passphrase, workers, ended.Token);
                    if (ring.TryAdd(key))
                    {
                        done.TrySetResult(key);
                    }
                    else
                    {
                        done.TrySetCanceled(CancellationToken.None);
                    }
                }
                catch (OperationCanceledException)
                {
                    done.TrySetCanceled(CancellationToken.None);
                }
                catch (Exception e)
                {
                    done.TrySetException(e);
                    // Nobody may be left to look at it.
                    _ = done.Task.Exception;
                }
            }
        }
    }
}
