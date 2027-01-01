using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.Core.Concurrency;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;
using QPortico.Ui.Theme;

namespace QPortico.Ui;

/// <summary>The Avalonia application: themes, and the main window the launcher composes.</summary>
public sealed partial class QPorticoApplication : Application
{
    /// <summary>
    /// The library of the toolkit that places the letters. Linux has one too, which it loads when it reads a
    /// font that is new: <c>OsTraits.LoadAhead</c> has to come first, or the program crashes.
    /// </summary>
    public const string TextLibrary = "libHarfBuzzSharp";

    private readonly Func<Window>? _mainWindow;
    private readonly ILogger _log = NullLogger.Instance;
    private readonly Workers? _workers;

    /// <summary>Creates the application without a window, for the designer and tests.</summary>
    public QPorticoApplication() { }

    /// <summary>Creates the application.</summary>
    /// <param name="mainWindow">Composes the main window, once the toolkit is ready.</param>
    /// <param name="keyboard">
    /// Shows that typed passwords are kept from other programs. The caller ends it after the UI loop.
    /// </param>
    /// <param name="log">Receives failures of what all windows have; null for a start without a log.</param>
    /// <param name="workers">Runs background tasks of all windows; null for a start without sessions.</param>
    public QPorticoApplication(
        Func<Window> mainWindow,
        SecureKeyboardUse keyboard,
        ILogger? log = null,
        Workers? workers = null
    )
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        _mainWindow = mainWindow;
        _log = log ?? _log;
        _workers = workers;
    }

    /// <summary>The platform's values.</summary>
    internal OsTraits Os { get; init; } = OsTraits.Current;

    /// <inheritdoc/>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (Os.HasApplicationMenu)
        {
            MacApplicationMenu.Create(this);
        }
    }

    /// <inheritdoc/>
    public override void OnFrameworkInitializationCompleted()
    {
        if (Os.HasApplicationMenu)
        {
            MacApplicationMenu.Correct(this);
        }
        AccentColors.Follow(this);
        // Before the first window.
        MinimizedPicture.Use(MinimizedPicture.Create(Os, OpenIcon, _log), _log);
        KeyboardLayout.Start(Os, _workers, _log);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _mainWindow?.Invoke();
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Opens the icon of the program, a PNG.</summary>
    /// <param name="side">One of its sides.</param>
    internal static Stream OpenIcon(int side) =>
        AssetLoader.Open(new Uri($"avares://QPortico.Ui.Avalonia/icons/qportico-{side}.png"));
}
