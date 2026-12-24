using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Controller;
using QPortico.App.Log;
using QPortico.Core.Concurrency;
using QPortico.Core.Config;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests;

public sealed class MainWindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("qportico-ui-").FullName;
    private readonly RecentLog _recent = new();
    private readonly LogHub _logs;
    private readonly Workers _workers;
    private readonly MainWindow _window;

    public MainWindowTests()
    {
        var file = new LogFile(Path.Combine(_folder, "logs"), OsTraits.Current);
        _logs = new LogHub(TextWriter.Null, LogLevel.Warning, _recent, file);
        _workers = new Workers(_logs.CreateLogger<Workers>());
        _window = new MainWindow(new LinuxTraits());
        _ = new MainController(
            _window,
            new AppServices(
                _workers,
                new AvaloniaUiDispatcher(),
                new UiActivity(),
                new SettingsLocation(_folder, SettingsMode.Requested),
                new SettingsStore(_folder, OsTraits.Current, _logs.CreateLogger<SettingsStore>()),
                _recent,
                file,
                _logs,
                OsTraits.Current
            )
        );
        _window.Show();
    }

    public void Dispose()
    {
        _window.Close();
        Task.Run(() => _workers.CloseAsync(TestSettings.Bound)).GetAwaiter().GetResult();
        _workers.Dispose();
        _logs.Dispose();
        Directory.Delete(_folder, recursive: true);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
    }

    [AvaloniaFact]
    public void The_window_opens_with_its_menus_and_empty_text()
    {
        var menu = Assert.IsType<Menu>(_window.FindControl<Decorator>("MenuHost")!.Child);

        Assert.Equal("QPortico", _window.Title);
        Assert.Equal(
            ["_File", "_View", "_Help"],
            menu.Items.Cast<MenuItem>().Select(item => item.Header)
        );
        Assert.Equal("No session is open.", _window.FindControl<TextBlock>("EmptyText")!.Text);
    }

    [AvaloniaFact]
    public async Task About_opens_a_dialog_with_details_and_licenses()
    {
        Choose(CommandId.About);
        await Until(() => _window.OwnedWindows.Count == 1);

        var dialog = Assert.IsType<AboutDialog>(_window.OwnedWindows[0]);
        Assert.StartsWith("QPortico ", dialog.FindControl<TextBlock>("NameText")!.Text);
        Assert.Contains(
            "Avalonia 12.",
            dialog.FindControl<SelectableTextBlock>("DetailsText")!.Text
        );
        Click(dialog.FindControl<Button>("LicensesButton")!);

        var licenses = Assert.IsType<TextWindow>(Assert.Single(dialog.OwnedWindows));
        Assert.Contains("Apache License", licenses.FindControl<TextBox>("Body")!.Text);
        licenses.Close();
        dialog.Close();
    }

    [AvaloniaFact]
    public void Exit_closes_the_window()
    {
        var closed = false;
        _window.Closed += (_, _) => closed = true;

        Choose(CommandId.Exit);

        Assert.True(closed);
    }

    [AvaloniaFact]
    public void A_theme_changes_the_application_and_moves_the_mark()
    {
        Choose(CommandId.ThemeDark);

        Assert.Equal(ThemeVariant.Dark, Application.Current!.ActualThemeVariant);
        Assert.True(Item(CommandId.ThemeDark).IsChecked);
        Assert.False(Item(CommandId.ThemeSystem).IsChecked);
    }

    [AvaloniaFact]
    public async Task Debug_log_file_keeps_its_mark_and_names_the_file()
    {
        Choose(CommandId.DebugLogFile);
        await Until(() => _window.FindControl<TextBlock>("NoticeText")!.Text is not null);

        Assert.True(Item(CommandId.DebugLogFile).IsChecked);
        Assert.Contains("qportico.log", _window.FindControl<TextBlock>("NoticeText")!.Text);
    }

    [AvaloniaFact]
    public async Task A_warning_shows_a_link_that_opens_the_log()
    {
        var link = _window.FindControl<HyperlinkButton>("WarningLink")!;
        Assert.False(link.IsVisible);

        _logs.CreateLogger("Test").LogWarning("odd");
        await Until(() => link.IsVisible);
        Click(link);

        var log = Assert.IsType<TextWindow>(Assert.Single(_window.OwnedWindows));
        Assert.EndsWith("odd", log.FindControl<TextBox>("Body")!.Text);
        Assert.False(link.IsVisible);
        log.Close();
    }

    [AvaloniaFact]
    public void The_busy_cursor_covers_owned_windows_and_ones_opened_meanwhile()
    {
        _window.ShowText("first", "", atEnd: false);
        _window.SetBusy(true);
        _window.ShowText("second", "", atEnd: false);

        Assert.NotNull(_window.Cursor);
        Assert.All(_window.OwnedWindows, owned => Assert.Same(_window.Cursor, owned.Cursor));

        _window.SetBusy(false);

        Assert.Null(_window.Cursor);
        Assert.All(_window.OwnedWindows, owned => Assert.Null(owned.Cursor));
        foreach (var owned in _window.OwnedWindows.ToList())
        {
            owned.Close();
        }
    }

    [AvaloniaFact]
    public void On_macOS_the_menus_are_native_and_About_is_in_the_application_menu()
    {
        var window = new MainWindow(new MacTraits());

        Assert.Null(window.FindControl<Decorator>("MenuHost")!.Child);
        Assert.Equal(["View", "Help"], Labels(NativeMenu.GetMenu(window)!));
        Assert.Equal(["About QPortico"], Labels(NativeMenu.GetMenu(Application.Current!)!));
    }

    private static IEnumerable<string?> Labels(NativeMenu menu) =>
        menu.Items.OfType<NativeMenuItem>().Select(item => item.Header);

    private static async Task Until(Func<bool> condition)
    {
        var end = DateTime.UtcNow + TestSettings.Bound;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < end, "The window did not change in time");
            await Task.Delay(10);
        }
    }

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private MenuItem Item(CommandId command) =>
        Assert.IsType<WindowMenuBar>(_window.MenuBar).Item(command);

    private void Choose(CommandId command) =>
        Item(command).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
}
