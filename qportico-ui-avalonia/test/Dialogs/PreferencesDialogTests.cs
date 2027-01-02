using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.Core.Util.Os;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Dialogs;

public sealed class PreferencesDialogTests
{
    private static readonly Preferences _defaults = Preferences.Of(new Settings());

    private Preferences? _chosen;

    [AvaloniaFact]
    public void It_shows_the_settings_and_gives_the_choice_back()
    {
        var dialog = Show(_defaults with { FontFamily = "Mock Mono" }, new WindowsTraits());
        Assert.Equal("Mock Mono", Font(dialog).SelectedItem);
        Assert.Equal("256", Box(dialog, "ConnectionsBox").SelectedItem);
        Assert.Equal("30 seconds", Box(dialog, "SocksBox").SelectedItem);
        AccessKeys.CheckControls(dialog);
        Assert.Equal("Font", ControlAutomationPeer.CreatePeerForElement(Font(dialog)).GetName());
        var size = ControlAutomationPeer.CreatePeerForElement(Box(dialog, "SizeBox"));
        Assert.Equal("Font size", size.GetName());
        Assert.Equal("Default (11 points)", Assert.IsAssignableFrom<IValueProvider>(size).Value);

        Box(dialog, "ThemeBox").SelectedItem = "Dark";
        Box(dialog, "ColorsBox").SelectedIndex = 1;
        Font(dialog).SelectedIndex = 0;
        Box(dialog, "SizeBox").SelectedItem = "20 points";
        Box(dialog, "ConnectionsBox").SelectedItem = "64";
        Box(dialog, "SocksBox").SelectedItem = "60 seconds";
        Check(dialog, "PicturesBox").IsChecked = false;
        Check(dialog, "PreviewBox").IsChecked = true;
        Assert.True(Check(dialog, "RecentBox").IsChecked);
        Check(dialog, "RecentBox").IsChecked = false;
        Check(dialog, "DebugBox").IsChecked = true;
        Ok(dialog);

        Assert.Equal(
            new Preferences(
                ThemeMode.Dark,
                QPortico.App.Theme.ColorSchemes.All[0].Id,
                null,
                20,
                Pictures: false,
                LeftOptionAsAlt: false,
                PreviewIcon: true,
                RecentHosts: false,
                new TunnelSettings(64, 60),
                DebugLogFile: true
            ),
            _chosen
        );
        Assert.False(dialog.IsVisible);
    }

    /// <summary>A number that only the settings file has is not changed by an OK.</summary>
    [AvaloniaFact]
    public void A_number_of_the_settings_file_stays()
    {
        var current = _defaults with { FontSize = 17, Tunnel = new TunnelSettings(100, 77) };
        var dialog = Show(current, new LinuxTraits());
        Assert.Equal("17 points", Box(dialog, "SizeBox").SelectedItem);

        Ok(dialog);

        Assert.Equal(current, _chosen);
    }

    /// <summary>A choice that does nothing on a system is not there.</summary>
    [AvaloniaFact]
    public void Each_system_has_its_choices()
    {
        Assert.Equal((false, false), Choices(new LinuxTraits()));
        Assert.Equal((true, false), Choices(new WindowsTraits()));
        Assert.Equal((false, true), Choices(new MacTraits()));

        (bool Preview, bool Option) Choices(OsTraits os)
        {
            var dialog = Show(_defaults, os);
            AccessKeys.CheckControls(dialog);
            dialog.Close();
            return (Check(dialog, "PreviewBox").IsVisible, Check(dialog, "OptionBox").IsVisible);
        }
    }

    [AvaloniaFact]
    public void An_error_keeps_it_open()
    {
        var dialog = new PreferencesDialog(_defaults, new LinuxTraits(), _ => "mock error", false);
        dialog.Show();

        Ok(dialog);

        Assert.True(dialog.IsVisible);
        Assert.Equal("mock error", dialog.FindControl<TextBlock>("ErrorText")!.Text);
        Assert.True(dialog.FindControl<LiveArea>("ErrorArea")!.IsOpen);
        dialog.Close();
    }

    [AvaloniaFact]
    public void Escape_changes_nothing()
    {
        var dialog = Show(_defaults, new LinuxTraits());
        Box(dialog, "ThemeBox").SelectedIndex = 1;

        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        Assert.Null(_chosen);
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public async Task The_shortcut_opens_it_once_and_OK_saves()
    {
        using var fixture = new WindowFixture();
        fixture.Window.KeyPressQwerty(
            PhysicalKey.Comma,
            RawInputModifiers.Control | RawInputModifiers.Shift
        );
        await Wait.Until(() => fixture.Window.OwnedWindows.Count == 1);
        fixture.Choose(CommandId.Preferences);
        var dialog = Assert.IsType<PreferencesDialog>(Assert.Single(fixture.Window.OwnedWindows));

        Box(dialog, "SocksBox").SelectedItem = "60 seconds";
        Ok(dialog);

        await Wait.Until(() => fixture.Settings.Current.Tunnel.SocksSeconds == 60);
    }

    private PreferencesDialog Show(Preferences current, OsTraits os, bool isFontRefused = false)
    {
        var dialog = new PreferencesDialog(
            current,
            os,
            choice =>
            {
                _chosen = choice;
                return null;
            },
            isFontRefused
        );
        dialog.Show();
        dialog.UpdateLayout();
        return dialog;
    }

    private static void Ok(PreferencesDialog dialog) =>
        WindowFixture.Click(dialog.FindControl<Button>("OkButton")!);

    private static ComboBox Box(PreferencesDialog dialog, string name) =>
        dialog.FindControl<ComboBox>(name)!;

    private static CheckBox Check(PreferencesDialog dialog, string name) =>
        dialog.FindControl<CheckBox>(name)!;

    private static ComboBox Font(PreferencesDialog dialog) => Box(dialog, "FontBox");
}
