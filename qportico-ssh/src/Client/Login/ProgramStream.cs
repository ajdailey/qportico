using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Tunnels;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// The connection to a host over the input and output of a program. The end of the program is a failure that says how
/// it ended. To dispose the stream stops the program.
/// </summary>
/// <param name="program">The program.</param>
/// <param name="run">Says why there is no more output.</param>
/// <param name="time">Measures the wait for the last output.</param>
/// <param name="over">Canceled when the program is gone and something else can hold its output open.</param>
internal sealed class ProgramStream(
    LocalProgram program,
    ProgramRun run,
    TimeProvider time,
    CancellationToken over
) : PipeStream
{
    /// <summary>It has no timer, and a read can still look at it after the end, so nothing disposes it.</summary>
    private readonly CancellationTokenSource _closed = new();

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var count = await ReadOutputAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (count > 0 || buffer.IsEmpty)
            {
                return count;
            }
        }
        catch (Exception e) when (IsClosing(e, cancellationToken))
        {
            throw new ObjectDisposedException(nameof(ProgramStream), e);
        }
        catch (IOException)
        {
            // The end of the program says more.
        }
        return await run.ExplainAsync().ConfigureAwait(false) is { } reason
            ? throw (_closed.IsCancellationRequested ? Closed() : reason)
            : 0;
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    )
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _closed.Token
        );
        try
        {
            await program.Input.WriteAsync(buffer, stop.Token).ConfigureAwait(false);
            await program.Input.FlushAsync(stop.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (IsClosing(e, cancellationToken))
        {
            throw new ObjectDisposedException(nameof(ProgramStream), e);
        }
        catch (IOException)
        {
            if (await run.ExplainAsync().ConfigureAwait(false) is { } reason)
            {
                throw _closed.IsCancellationRequested ? Closed() : reason;
            }
            throw;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closed.Cancel();
            program.RequestEnd();
        }
        base.Dispose(disposing);
    }

    private static ObjectDisposedException Closed() => new(nameof(ProgramStream));

    private bool IsClosing(Exception failure, CancellationToken cancel) =>
        _closed.IsCancellationRequested
        && !cancel.IsCancellationRequested
        && failure is OperationCanceledException or IOException or ObjectDisposedException;

    private async ValueTask<int> ReadOutputAsync(Memory<byte> buffer, CancellationToken cancel)
    {
        if (!over.IsCancellationRequested)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(
                cancel,
                _closed.Token,
                over
            );
            try
            {
                return await program.Output.ReadAsync(buffer, stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (IsOver(cancel))
            {
                // What the program wrote last can still be in the pipe.
            }
        }
        using var limit = new CancellationTokenSource(ProgramRun.Rest, time);
        using var last = CancellationTokenSource.CreateLinkedTokenSource(
            cancel,
            _closed.Token,
            limit.Token
        );
        try
        {
            return await program.Output.ReadAsync(buffer, last.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (IsOver(cancel))
        {
            // The program has ended and a child holds the pipe: the end of the stream.
            return 0;
        }
    }

    private bool IsOver(CancellationToken cancel) =>
        !cancel.IsCancellationRequested && !_closed.IsCancellationRequested;
}
