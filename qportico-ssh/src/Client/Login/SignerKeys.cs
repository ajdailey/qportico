using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Agent;
using QPortico.Ssh.Client.Files;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// The key of a signer from outside. It can fail in any way, also by never answering, which costs only
/// this credential.
/// </summary>
/// <param name="signer">Signs.</param>
/// <param name="questions">Watches the connection while it does: it can ask the user.</param>
/// <param name="parts">Runs it, measures its time and learns why it is skipped.</param>
internal sealed class SignerKeys(ISshSigner signer, LoginQuestions questions, LoginParts parts)
    : IKeySource
{
    private OutsideKey? _key;
    private bool _offered;

    public Task<OfferedKey?> OfferAsync()
    {
        if (!_offered)
        {
            _offered = true;
            try
            {
                _key = OutsideKey.Read(signer.PublicKey, parts.Time.GetUtcNow());
                return Task.FromResult<OfferedKey?>(_key.Offered);
            }
            catch (Exception e)
            {
                parts.Log.Information($"Skipped a signer: {ShownText.Of(e.Message)}");
            }
        }
        return Task.FromResult<OfferedKey?>(null);
    }

    public async Task<byte[]?> SignAsync(string algorithm, ReadOnlyMemory<byte> data)
    {
        using var late = new CancellationTokenSource(AgentClient.SignBound, parts.Time);
        try
        {
            // A copy: a signer that is late can still read it.
            var copy = data.ToArray();
            var signature = await questions
                .SignAsync(async stop =>
                {
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(
                        stop,
                        late.Token
                    );
                    return await RunAsync(algorithm, copy, either.Token).ConfigureAwait(false);
                })
                .ConfigureAwait(false);
            if (signature is not null)
            {
                return _key!.Check(algorithm, data.Span, signature);
            }
            parts.Log.Information("A signer refused to sign");
        }
        catch (OperationCanceledException) when (late.IsCancellationRequested && !questions.IsOver)
        {
            parts.Log.Warning(
                $"A signer is not used: no answer within {AgentClient.SignBound.TotalSeconds} s"
            );
        }
        catch (Exception e) when (!questions.IsOver)
        {
            parts.Log.Warning($"A signer failed: {ShownText.Of(e.Message)}");
        }
        return null;
    }

    public void Release(bool refused) { }

    /// <summary>It never has a private key.</summary>
    public bool Rest() => false;

    /// <summary>
    /// Runs the signer on a worker, as it can block before it returns its task. A cancel ends the wait
    /// at once; the worker goes on until the signer returns.
    /// </summary>
    private async Task<byte[]?> RunAsync(
        string algorithm,
        ReadOnlyMemory<byte> data,
        CancellationToken cancel
    )
    {
        var done = new TaskCompletionSource<byte[]?>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var started = parts.Workers.TryStart("sign", async closing =>
        {
            using var ended = CancellationTokenSource.CreateLinkedTokenSource(cancel, closing);
            try
            {
                done.TrySetResult(
                    await signer
                        .SignAsync(algorithm, data, ended.Token)
                        .AsTask()
                        .WaitAsync(ended.Token)
                        .ConfigureAwait(false)
                );
            }
            catch (Exception e)
            {
                done.TrySetException(e);
                // Nobody may be left to look at it.
                _ = done.Task.Exception;
            }
        });
        return started
            ? await done.Task.WaitAsync(cancel).ConfigureAwait(false)
            : throw new OperationCanceledException("The program is closing.");
    }
}
