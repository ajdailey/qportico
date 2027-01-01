using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;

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

    /// <summary>Creates the application without a window, for the designer and tests.</summary>
    public QPorticoApplication() { }

    /// <summary>Creates the application.</summary>
    /// <param name="mainWindow">Composes the main window, once the toolkit is ready.</param>
    /// <param name="keyboard">
    /// Shows that typed passwords are kept from other programs. The caller ends it after the UI loop.
    /// </param>
    public QPorticoApplication(Func<Window> mainWindow, SecureKeyboardUse keyboard)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        _mainWindow = mainWindow;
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
            MacApplicationMenu.NameQuit(this);
        }
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = _mainWindow?.Invoke();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
