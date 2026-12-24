using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using QPortico.App.About;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;

namespace QPortico.Ui;

/// <summary>The main window.</summary>
public sealed partial class MainWindow : Window, IMainView
{
    private readonly WindowBusyCursor _busyCursor;

    /// <summary>Creates the window for the running platform, for the designer.</summary>
    public MainWindow()
        : this(OsTraits.Current) { }

    /// <summary>Creates the window; the caller shows it.</summary>
    /// <param name="os">The platform's values.</param>
    public MainWindow(OsTraits os)
    {
        InitializeComponent();
        _busyCursor = new WindowBusyCursor(this, os.BusyCursor);
        MenuBar = MenuBar.Create(os);
        MenuBar.Attach(this, MenuHost, Choose);
        EmptyText.Text = Messages.Get(UiText.MainEmpty);
        WarningLink.Content = Messages.Get(UiText.StatusWarnings);
        ToolTip.SetTip(WarningLink, Messages.Get(UiText.StatusWarningsTip));
        WarningLink.Click += (_, _) => Choose(CommandId.ShowLog);
    }

    /// <inheritdoc/>
    public event Action<CommandId>? CommandChosen;

    /// <inheritdoc/>
    public string Toolkit { get; } =
        "Avalonia "
        + typeof(Window)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];

    internal MenuBar MenuBar { get; }

    /// <inheritdoc/>
    public void SetTitle(string title) => Title = title;

    /// <inheritdoc/>
    public void SetTheme(ThemeMode mode)
    {
        Application.Current!.RequestedThemeVariant = mode switch
        {
            ThemeMode.Light => ThemeVariant.Light,
            ThemeMode.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
        SetMark(CommandId.ThemeSystem, mode == ThemeMode.System);
        SetMark(CommandId.ThemeLight, mode == ThemeMode.Light);
        SetMark(CommandId.ThemeDark, mode == ThemeMode.Dark);
    }

    /// <inheritdoc/>
    public void SetMark(CommandId command, bool marked) => MenuBar.SetMark(command, marked);

    /// <inheritdoc/>
    public void SetBusy(bool busy) => _busyCursor.Set(busy);

    /// <inheritdoc/>
    public void ShowNotice(string message)
    {
        NoticeText.Text = message;
        ToolTip.SetTip(NoticeText, message);
    }

    /// <inheritdoc/>
    public void ShowWarningMarker(bool shown) => WarningLink.IsVisible = shown;

    /// <inheritdoc/>
    public void ShowAbout(AboutInfo about, string licenses)
    {
        var dialog = new AboutDialog(about, licenses);
        _busyCursor.Apply(dialog);
        _ = dialog.ShowDialog(this);
    }

    /// <inheritdoc/>
    public void ShowText(string title, string text, bool atEnd)
    {
        var window = new TextWindow(title, text, atEnd);
        _busyCursor.Apply(window);
        window.Show(this);
    }

    /// <inheritdoc/>
    public void CopyText(string text) => _ = Clipboard?.SetTextAsync(text);

    /// <inheritdoc/>
    public void OpenFolder(string folder, Action failed) =>
        _ = LaunchAsync(Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)), failed);

    /// <inheritdoc/>
    public void OpenPage(Uri page, Action failed) =>
        _ = LaunchAsync(Launcher.LaunchUriAsync(page), failed);

    private static async Task LaunchAsync(Task<bool> launch, Action failed)
    {
        bool opened;
        try
        {
            opened = await launch;
        }
        catch (Exception)
        {
            // The caller reports it; the toolkit's exceptions differ by platform.
            opened = false;
        }
        if (!opened)
        {
            failed();
        }
    }

    private void Choose(CommandId command) => CommandChosen?.Invoke(command);
}
