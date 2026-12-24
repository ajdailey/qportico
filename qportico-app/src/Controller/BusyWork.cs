using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Concurrency;

namespace QPortico.App.Controller;

/// <summary>
/// Runs work the user waits for: the busy cursor shows until its result was handled, also when the
/// work or the handler throws.
/// </summary>
/// <param name="workers">Runs the work.</param>
/// <param name="ui">Posts the result.</param>
/// <param name="activity">Names the result's handling.</param>
/// <param name="busy">The window's counter.</param>
public sealed class BusyWork(
    Workers workers,
    IUiDispatcher ui,
    UiActivity activity,
    BusyCounter busy
)
{
    /// <summary>Starts work. Call on the UI thread.</summary>
    /// <param name="name">Names the work in the log.</param>
    /// <param name="work">Runs on a worker.</param>
    /// <param name="done">
    /// Takes the result on the UI thread. It is not called when the work throws, which the workers
    /// log.
    /// </param>
    /// <returns>False, with nothing started, once the workers are closed.</returns>
    public bool Start<T>(string name, Func<CancellationToken, T> work, Action<T> done)
    {
        busy.Raise();
        var started = workers.TryStart(name, stop =>
        {
            Action handle = () => { };
            try
            {
                var result = work(stop);
                handle = () => done(result);
            }
            finally
            {
                ui.Post(() => Finish(name, handle));
            }
            return Task.CompletedTask;
        });
        if (!started)
        {
            busy.Lower();
        }
        return started;
    }

    private void Finish(string name, Action handle)
    {
        try
        {
            activity.Run(name, handle);
        }
        finally
        {
            busy.Lower();
        }
    }
}
