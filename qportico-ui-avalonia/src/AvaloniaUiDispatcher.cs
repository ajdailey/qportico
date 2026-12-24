using Avalonia.Threading;
using QPortico.App.View;

namespace QPortico.Ui;

/// <summary>Posts to the Avalonia UI thread; nothing else in QPortico does.</summary>
public sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    /// <inheritdoc/>
    public bool IsUiThread => Dispatcher.UIThread.CheckAccess();

    /// <inheritdoc/>
    public void Post(Action task) => Dispatcher.UIThread.Post(task);

    /// <summary>Handles exceptions that escape an event on the UI thread.</summary>
    /// <param name="handle">Returns true to keep the program running.</param>
    public static void OnFailure(Func<Exception, bool> handle) =>
        Dispatcher.UIThread.UnhandledException += (_, failure) =>
            failure.Handled = handle(failure.Exception);
}
