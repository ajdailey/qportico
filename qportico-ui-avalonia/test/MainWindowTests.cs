using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.Command;
using QPortico.App.Log;
using QPortico.Core.Util.Os;

namespace QPortico.Ui.Tests;

public sealed class MainWindowTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void TheWindow_opens_with_its_menus_and_empty_text()
    {
        var menu = Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

        Assert.Equal("QPortico", Window.Title);
        Assert.Equal(
            ["_File", "_Edit", "_View", "_Window", "_Help"],
            menu.Items.Cast<MenuItem>().Select(item => item.Header)
        );
        Assert.Equal("No session is open.", Window.FindControl<TextBlock>("EmptyText")!.Text);
    }

    [AvaloniaFact]
    public async Task About_opens_a_dialog_with_details_and_licenses()
    {
        _fixture.Choose(CommandId.About);
        await Wait.Until(() => Window.OwnedWindows.Count == 1);

        var dialog = Assert.IsType<AboutDialog>(Window.OwnedWindows[0]);
        Assert.StartsWith("QPortico ", dialog.FindControl<TextBlock>("NameText")!.Text);
        Assert.Contains(
            "Avalonia 12.",
            dialog.FindControl<SelectableTextBlock>("DetailsText")!.Text
        );
        dialog.UpdateLayout();
        AccessKeys.CheckControls(dialog);
        WindowFixture.Click(dialog.FindControl<Button>("LicensesButton")!);

        var licenses = Assert.IsType<TextWindow>(Assert.Single(dialog.OwnedWindows));
        Assert.False(dialog.CanMinimize);
        Assert.False(licenses.CanMinimize);
        licenses.UpdateLayout();
        AccessKeys.CheckControls(licenses);
        Assert.Contains("Apache License", licenses.FindControl<TextBox>("Body")!.Text);
        licenses.Close();
        dialog.Close();
    }

    [AvaloniaFact]
    public void Exit_closes_the_window()
    {
        var closed = false;
        Window.Closed += (_, _) => closed = true;

        _fixture.Choose(CommandId.Exit);

        Assert.True(closed);
    }

    [AvaloniaFact]
    public void A_theme_changes_the_application_and_moves_the_mark()
    {
        _fixture.Choose(CommandId.ThemeDark);

        Assert.Equal(ThemeVariant.Dark, Application.Current!.ActualThemeVariant);
        Assert.True(_fixture.Item(CommandId.ThemeDark).IsChecked);
        Assert.False(_fixture.Item(CommandId.ThemeSystem).IsChecked);
    }

    [AvaloniaFact]
    public async Task Debug_log_file_keeps_its_mark_and_names_the_file()
    {
        _fixture.Choose(CommandId.DebugLogFile);
        await Wait.Until(() => Window.FindControl<TextBlock>("NoticeText")!.Text is not null);

        Assert.True(_fixture.Item(CommandId.DebugLogFile).IsChecked);
        Assert.Contains("qportico.log", Window.FindControl<TextBlock>("NoticeText")!.Text);
    }

    [AvaloniaFact]
    public async Task A_warning_shows_a_link_that_opens_the_log()
    {
        var link = Window.FindControl<HyperlinkButton>("WarningLink")!;
        Assert.False(link.IsVisible);

        _fixture.Logs.CreateLogger("Test").LogWarning("odd");
        await Wait.Until(() => link.IsVisible);
        WindowFixture.Click(link);

        var log = Assert.IsType<TextWindow>(Assert.Single(Window.OwnedWindows));
        Assert.True(log.CanMinimize);
        Assert.EndsWith("odd", log.FindControl<TextBox>("Body")!.Text);
        Assert.False(link.IsVisible);
        log.Close();
    }

    [AvaloniaFact]
    public void The_busy_cursor_covers_ownedWindows_and_ones_opened_meanwhile()
    {
        Window.ShowText("first", "", atEnd: false);
        Window.SetBusy(true);
        Window.ShowText("second", "", atEnd: false);

        Assert.NotNull(Window.Cursor);
        Assert.All(Window.OwnedWindows, owned => Assert.Same(Window.Cursor, owned.Cursor));

        Window.SetBusy(false);

        Assert.Null(Window.Cursor);
        Assert.All(Window.OwnedWindows, owned => Assert.Null(owned.Cursor));
        foreach (var owned in Window.OwnedWindows.ToList())
        {
            owned.Close();
        }
    }

    [AvaloniaFact]
    public void On_macOS_the_menus_are_native_and_About_and_Preferences_are_in_the_application_menu()
    {
        var window = new MainWindow(new MacTraits(), new UiActivity(), NullLoggerFactory.Instance);

        Assert.Null(window.FindControl<Decorator>("MenuHost")!.Child);
        Assert.Equal(
            ["File", "Edit", "View", "Window", "Help"],
            Labels(NativeMenu.GetMenu(window)!)
        );
        Assert.Equal(
            ["About QPortico", "-", "Preferences..."],
            Labels(NativeMenu.GetMenu(Application.Current!)!)
        );
        var zoom = NativeMenu
            .GetMenu(window)!
            .Items.OfType<NativeMenuItem>()
            .SelectMany(item => item.Menu!.Items.OfType<NativeMenuItem>())
            .Single(item => item.Header == "Zoom In");
        Assert.Equal(new KeyGesture(Key.OemPlus, KeyModifiers.Meta), zoom.Gesture);
    }

    /// <summary>
    /// Windows takes the size it needs, 20 and 40 pixels at a scale of 125 %. X11 gets one picture, the largest the file has, and the
    /// window manager scales it.
    /// </summary>
    [AvaloniaFact]
    public void The_icon_file_has_every_small_size_and_loads_as_its_largest_picture()
    {
        var file = new Uri("avares://QPortico.Ui.Avalonia/icons/qportico.ico");
        using var stream = AssetLoader.Open(file);
        using var reader = new BinaryReader(stream);
        reader.ReadInt32();
        var sizes = new int[reader.ReadInt16()];
        for (var index = 0; index < sizes.Length; index++)
        {
            // 0 stands for 256. An entry has 16 bytes, the width first.
            sizes[index] = reader.ReadByte() is var width and not 0 ? width : 256;
            reader.ReadBytes(15);
        }
        using var again = AssetLoader.Open(file);
        using var picture = new Bitmap(again);

        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 128, 256], sizes);
        Assert.Equal(new PixelSize(256, 256), picture.PixelSize);
    }

    [AvaloniaFact]
    public void The_built_menus_have_access_keys_and_the_shortcuts_of_the_table()
    {
        var keymap = Keymap.Defaults(mac: false);
        var menu = Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

        AccessKeys.Check(menu.Items.OfType<MenuItem>());
        Assert.Equal("Ctrl+=", _fixture.Item(CommandId.ZoomIn).Keys);
        Assert.Equal("Ctrl+Shift+C", _fixture.Item(CommandId.Copy).Keys);
        foreach (var command in keymap.Bindings.Select(binding => binding.Command))
        {
            Assert.Equal(keymap.MenuText(command), _fixture.Item(command).Keys);
        }
    }

    [AvaloniaFact]
    public async Task On_macOS_Option_shows_no_access_keys_and_Cmd_runs_the_shortcuts()
    {
        using var mac = new WindowFixture(new MacTraits());
        var (shell, _) = await mac.Open();
        mac.Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        mac.Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        Assert.False(mac.Window.GetValue(AccessText.ShowAccessKeyProperty));
        Assert.True(mac.Terminal.IsFocused);
        mac.Window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Meta);
        Assert.Null(mac.Window.SelectedSession);
        Assert.Equal("", shell.Input);
    }

    [AvaloniaFact]
    public async Task On_macOS_the_View_menu_has_the_setting_of_the_left_Option_key()
    {
        using var mac = new WindowFixture(new MacTraits());
        var item = NativeMenu
            .GetMenu(mac.Window)!
            .Items.OfType<NativeMenuItem>()
            .SelectMany(menu => menu.Menu!.Items.OfType<NativeMenuItem>())
            .Single(item => item.Header == "Use Left Option as Alt");
        await mac.Open();
        Assert.False(item.IsChecked);
        Assert.False(mac.Terminal.LeftOptionAsAlt);

        ((INativeMenuItemExporterEventsImplBridge)item).RaiseClicked();

        Assert.True(item.IsChecked);
        Assert.True(mac.Terminal.LeftOptionAsAlt);
    }

    private static IEnumerable<string?> Labels(NativeMenu menu) =>
        menu.Items.OfType<NativeMenuItem>().Select(item => item.Header);
}
