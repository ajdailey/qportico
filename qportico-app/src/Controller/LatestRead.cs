using QPortico.App.View;
using QPortico.Core.Concurrency;

namespace QPortico.App.Controller;

/// <summary>
/// Reads something on a worker and hands the result to the UI thread, unless something else was asked for meanwhile.
/// Call the members on the UI thread.
/// </summary>
/// <typeparam name="T">The result.</typeparam>
/// <param name="name">The name of the task.</param>
/// <param name="workers">Runs the reads.</param>
/// <param name="ui">Posts the result.</param>
/// <param name="done">Takes the result on the UI thread.</param>
/// <param name="clock">Waits out <paramref name="pause"/>.</param>
/// <param name="pause">How long nothing else may be asked for before a read starts.</param>
internal sealed class LatestRead<T>(
    string name,
    Workers workers,
    IUiDispatcher ui,
    Action<T> done,
    TimeProvider clock,
    TimeSpan pause = default
)
{
    private volatile int _generation;

    /// <summary>Starts a read, whose result is the next one to arrive. A failure is logged and gives no result.</summary>
    internal void Ask(Func<CancellationToken, Task<T>> read)
    {
        var mine = ++_generation;
        workers.TryStart(name, async stop =>
        {
            await Task.Delay(pause, clock, stop).ConfigureAwait(false);
            if (mine != _generation)
            {
                return;
            }
            var result = await read(stop).ConfigureAwait(false);
            ui.Post(name, () =>
            {
                if (mine == _generation)
                {
                    done(result);
                }
            });
        });
    }

    /// <summary>Drops the results of the reads that run.</summary>
    internal void Forget() => _generation++;
}
