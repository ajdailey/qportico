using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.Ssh.Client.Login;

/// <summary>One run of the program that connects to a host, from its start until it is gone.</summary>
internal sealed class ProgramRun : IAsyncDisposable
{
    /// <summary>
    /// The time for the last output after the end of the program. A daemon that it left behind can hold the pipe open.
    /// </summary>
    internal static readonly TimeSpan Rest = TimeSpan.FromSeconds(1);

    private readonly LocalProgram _program;
    private readonly TimeProvider _time;

    /// <summary>Ends the wait and the read of the errors. It has no timer, so nothing disposes it.</summary>
    private readonly CancellationTokenSource _cut = new();

    /// <summary>Canceled a moment after the end of the program. It has no timer, so nothing disposes it.</summary>
    private readonly CancellationTokenSource _over = new();

    private readonly TaskCompletionSource _isRead = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>Takes over a program that has just been started.</summary>
    /// <param name="program">The program.</param>
    /// <param name="name">Names it in the log.</param>
    /// <param name="arguments">Its arguments, which its errors can repeat.</param>
    /// <param name="parts">Reads its errors.</param>
    internal ProgramRun(
        LocalProgram program,
        string name,
        IEnumerable<string> arguments,
        LoginParts parts
    )
    {
        (_program, _time) = (program, parts.Time);
        Errors = new ProgramErrors(parts.Log, parts.Time, name, arguments);
        Stream = new ProgramStream(program, this, parts.Time, _over.Token);
        if (!parts.Workers.TryStart("proxy-command", _ => WatchAsync()))
        {
            // The login has ended too, and disposes this.
            _isRead.SetResult();
        }
    }

    internal ProgramErrors Errors { get; }

    internal ProgramStream Stream { get; }

    /// <summary>
    /// Says why there is no more output. The end of the output comes a moment before the end of the program.
    /// </summary>
    /// <returns>Null when the program goes on.</returns>
    internal async Task<SshException?> ExplainAsync()
    {
        await Task.WhenAll(_program.Ended, _isRead.Task)
            .WaitAsync(Rest + Rest, _time)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (!_program.Ended.IsCompleted)
        {
            return null;
        }
        var exit = await _program.Ended.ConfigureAwait(false);
        var how =
            exit is null ? ""
            : exit.Signal is { } signal ? $", signal {signal}"
            : $", exit code {exit.Status}";
        return new SshException(
            SshFailure.ProgramEnded,
            $"The program that connects has ended{how}."
        )
        {
            ProgramExit = exit,
            ProgramErrors = Errors.Text,
        };
    }

    /// <summary>Returns once the program and those it started have ended. Call it from one flow at a time.</summary>
    public async ValueTask DisposeAsync()
    {
        await Stream.DisposeAsync().ConfigureAwait(false);
        await _program.EndAsync().ConfigureAwait(false);
        // What it wrote last can still be in the pipe, and tells why the login failed.
        await _isRead
            .Task.WaitAsync(Rest + Rest, _time)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await _cut.CancelAsync().ConfigureAwait(false);
        await _isRead.Task.ConfigureAwait(false);
        await _program.DisposeAsync().ConfigureAwait(false);
    }

    private async Task WatchAsync()
    {
        var reading = Errors.ReadAsync(_program.Errors, _cut.Token);
        try
        {
            await _program.Ended.WaitAsync(_cut.Token).ConfigureAwait(false);
            await Task.WhenAny(reading, Task.Delay(Rest, _time, _cut.Token)).ConfigureAwait(false);
            _isRead.SetResult();
            await Task.Delay(Rest, _time, _cut.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The login or session is over, so nobody waits for the output.
        }
        finally
        {
            _isRead.TrySetResult();
            await _over.CancelAsync().ConfigureAwait(false);
        }
        await reading.ConfigureAwait(false);
    }
}
