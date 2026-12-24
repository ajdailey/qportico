using System.Diagnostics;

namespace QPortico.App.Log;

/// <summary>
/// The trail of UI operations, for <see cref="EventLoopWatchdog"/>: the ones in progress and the
/// last ones finished. <see cref="Run"/> is called on the UI thread; <see cref="Trail"/> from any
/// thread.
/// </summary>
public sealed class UiActivity
{
    /// <summary>The number of finished operations kept.</summary>
    public const int Recent = 8;

    private readonly Lock _lock = new();
    private readonly List<(string Name, long Start)> _open = [];
    private readonly Queue<string> _recent = [];

    /// <summary>Runs an operation under a name; operations can nest.</summary>
    /// <param name="name">The operation, as the log names it.</param>
    /// <param name="operation">The operation.</param>
    public void Run(string name, Action operation)
    {
        lock (_lock)
        {
            _open.Add((name, Stopwatch.GetTimestamp()));
        }
        try
        {
            operation();
        }
        finally
        {
            lock (_lock)
            {
                _open.RemoveAt(_open.Count - 1);
                if (_recent.Count == Recent)
                {
                    _recent.Dequeue();
                }
                _recent.Enqueue(name);
            }
        }
    }

    /// <summary>
    /// Describes the trail in one line, for example <c>in About (120 ms); before it ShowLog</c>.
    /// <c>in the toolkit</c> means that no operation of QPortico is in progress: the time goes to
    /// layout, painting or the system.
    /// </summary>
    public string Trail()
    {
        lock (_lock)
        {
            var open =
                _open.Count == 0
                    ? "in the toolkit"
                    : $"in {string.Join(" > ", _open.Select(entry => entry.Name))} "
                        + $"({(long)Stopwatch.GetElapsedTime(_open[^1].Start).TotalMilliseconds} ms)";
            return _recent.Count == 0
                ? open
                : $"{open}; before it {string.Join(", ", _recent.Reverse())}";
        }
    }
}
