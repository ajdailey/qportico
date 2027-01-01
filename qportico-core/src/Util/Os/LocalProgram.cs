using QPortico.Core.Terminal;

namespace QPortico.Core.Util.Os;

/// <summary>What to start. It can hold a password: never log it.</summary>
/// <param name="Path">The full path of the program.</param>
/// <param name="Arguments">Its arguments, which it gets as they are.</param>
/// <param name="Folder">The full path of the folder it starts in.</param>
/// <param name="Environment">All of its environment.</param>
public sealed record ProgramStart(
    string Path,
    IReadOnlyList<string> Arguments,
    string Folder,
    IReadOnlyDictionary<string, string> Environment
)
{
    /// <summary>Returns a fixed text.</summary>
    public override string ToString() => nameof(ProgramStart);

    /// <summary>Refuses a null character, at which the system would cut a text.</summary>
    /// <exception cref="IOException">There is one.</exception>
    internal void RequireWhole()
    {
        if (
            Arguments
                .Concat([Path, Folder])
                .Concat(Environment.SelectMany(each => new[] { each.Key, each.Value }))
                .Any(text => text.Contains('\0', StringComparison.Ordinal))
        )
        {
            throw new IOException("A text for the program holds a null character.");
        }
    }
}

/// <summary>
/// A running program with the programs it has started. When it ends, by itself or by <see cref="RequestEnd"/>, the others
/// are ended too. On Linux and macOS, one that leaves the group of the program, as a daemon does, is not found. Callable
/// from any thread. Dispose it.
/// </summary>
public abstract class LocalProgram : IAsyncDisposable
{
    /// <summary>The time a program has to end after <see cref="RequestEnd"/> before it is killed.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);

    /// <summary>The longest wait for the system to end a killed program.</summary>
    private static readonly TimeSpan _killed = TimeSpan.FromSeconds(1);

    private protected TaskCompletionSource<ProgramExit?> Done { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What the program reads. A write waits while the program does not read.</summary>
    public abstract Stream Input { get; }

    /// <summary>
    /// What the program writes. Read it with one flow. On Windows a read ends only with the program, whatever its token
    /// says.
    /// </summary>
    public abstract Stream Output { get; }

    /// <summary>What it writes as errors. Read it, because a program waits once the pipe is full.</summary>
    public abstract Stream Errors { get; }

    /// <summary>
    /// Completes when the program has ended and those it started are killed. On Windows it waits up to
    /// <see cref="Patience"/> for these too, because they hold their folder until then. The result is null when the system
    /// does not say how the program ended.
    /// </summary>
    public Task<ProgramExit?> Ended => Done.Task;

    /// <summary>Asks the program to end. Windows has no such request, so it is killed there. Returns at once.</summary>
    public abstract void RequestEnd();

    /// <summary>Ends the program with all it has started. Returns at once.</summary>
    private protected abstract void Kill();

    /// <summary>Stops the program, kills it when it does not end, and waits for that.</summary>
    /// <returns>False when the system has not ended it in time, for example during a wait for a network drive.</returns>
    public async Task<bool> EndAsync()
    {
        RequestEnd();
        if (await IsEndedAsync(Patience).ConfigureAwait(false))
        {
            return true;
        }
        Kill();
        return await IsEndedAsync(_killed).ConfigureAwait(false);
    }

    /// <summary>Ends the program and closes its pipes. End every read and write before.</summary>
    public async ValueTask DisposeAsync()
    {
        await EndAsync().ConfigureAwait(false);
        await Input.DisposeAsync().ConfigureAwait(false);
        await Output.DisposeAsync().ConfigureAwait(false);
        await Errors.DisposeAsync().ConfigureAwait(false);
        Free();
        GC.SuppressFinalize(this);
    }

    /// <summary>Frees what the system keeps for the program.</summary>
    private protected virtual void Free() { }

    private async Task<bool> IsEndedAsync(TimeSpan bound)
    {
        await ((Task)Ended).WaitAsync(bound).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return Ended.IsCompleted;
    }
}
