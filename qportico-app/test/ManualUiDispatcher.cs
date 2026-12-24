using System.Collections.Concurrent;
using QPortico.App.View;

namespace QPortico.App.Tests;

/// <summary>Holds posted tasks until the test, as the UI thread, runs them.</summary>
internal sealed class ManualUiDispatcher : IUiDispatcher
{
    private readonly BlockingCollection<Action> _posted = [];

    public bool IsUiThread => true;

    public void Post(Action task) => _posted.Add(task);

    /// <summary>Waits for the next task and runs it.</summary>
    internal void RunNext()
    {
        Assert.True(_posted.TryTake(out var task, TestSettings.Bound), "Nothing was posted");
        task();
    }
}
