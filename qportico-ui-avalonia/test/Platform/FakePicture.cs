using Avalonia.Controls;
using Microsoft.Extensions.Logging;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Platform;

/// <summary>Records which windows show the picture, in place of the system.</summary>
internal sealed class FakePicture : IMinimizedPicture
{
    public bool IsAlways { get; init; }

    internal List<Window> Windows { get; } = [];

    /// <summary>Those whose previews show the picture.</summary>
    internal HashSet<Window> On { get; } = [];

    internal List<bool> WereActive { get; } = [];

    /// <summary>What the system calls before it minimizes a window.</summary>
    internal Dictionary<Window, Action> Minimizes { get; } = [];

    /// <summary>The windows that are being drawn. The test completes them.</summary>
    internal List<(Window Window, TaskCompletionSource Drawn)> Draws { get; } = [];

    /// <summary>How many calls fail first.</summary>
    internal int Failures { get; set; }

    public void Set(Window window, bool isOn, Action minimizes)
    {
        Windows.Add(window);
        WereActive.Add(window.IsActive);
        Minimizes[window] = minimizes;
        Switch(window, isOn);
    }

    public void Switch(Window window, bool isOn)
    {
        if (Failures-- > 0)
        {
            throw new InvalidOperationException("mock");
        }
        _ = isOn ? On.Add(window) : On.Remove(window);
    }

    public Task DrawAsync(Window window)
    {
        // The rest runs inside SetResult.
        var drawn = new TaskCompletionSource();
        Draws.Add((window, drawn));
        return drawn.Task;
    }
}

/// <summary>Keeps the lines of a log.</summary>
internal sealed class ListLog : ILogger
{
    internal List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    ) => Lines.Add(formatter(state, exception));
}
