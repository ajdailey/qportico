using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Controller;
using QPortico.App.I18n;

namespace QPortico.App.Tests.Controller;

/// <summary>What the Preferences dialog shows and changes.</summary>
public sealed class PreferencesControllerTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeMainView _view = new() { BadFont = "Mock Serif" };

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    private Settings Saved => _services.App.Settings.Current;

    [Fact]
    public async Task Each_choice_counts_at_once_and_is_saved()
    {
        var controller = new MainController(_view, _services.App);
        controller.Open(new("river", null, 22));
        var (shown, submit) = Open();
        Assert.Equal(Preferences.Of(new Settings()), shown);
        var chosen = new Preferences(
            ThemeMode.Dark,
            "dark",
            "Mock Mono",
            20,
            Pictures: false,
            LeftOptionAsAlt: true,
            PreviewIcon: true,
            RecentHosts: false,
            new TunnelSettings(64, 60),
            DebugLogFile: true
        );

        Assert.Null(submit(chosen));

        var tab = _view.Sessions[0];
        Assert.Equal(ThemeMode.Dark, _view.Theme);
        Assert.Equal(("Mock Mono", 20), (tab.Look.FontFamily, tab.Look.FontPoints));
        Assert.True(tab.LeftOptionAsAlt);
        Assert.True(_view.PreviewIcon);
        Assert.False(_view.Marks[CommandId.Pictures]);
        Assert.True(_view.Marks[CommandId.LeftOptionAsAlt]);
        await Wait.Until(() => Preferences.Of(Saved) == chosen);
        _services.Ui.RunUntil(() => _view.Marks.GetValueOrDefault(CommandId.DebugLogFile));
        Assert.Equal(chosen, Open().Shown);
    }

    /// <summary>A command can change a setting while the dialog is open.</summary>
    [Fact]
    public async Task What_the_user_did_not_change_stays_as_it_is_now()
    {
        _ = new MainController(_view, _services.App);
        var (shown, submit) = Open();
        _view.Choose(CommandId.ThemeDark);
        _view.Choose(CommandId.ZoomIn);

        Assert.Null(submit(shown with { Pictures = false }));

        await Wait.Until(() => !Saved.Pictures);
        Assert.Equal(ThemeMode.Dark, Saved.Theme);
        Assert.NotEqual(0, Saved.Font.Zoom);
    }

    /// <summary>A zoom would hide it.</summary>
    [Fact]
    public async Task A_new_size_ends_the_zoom()
    {
        _ = new MainController(_view, _services.App);
        _view.Choose(CommandId.ZoomIn);
        var (shown, submit) = Open();

        Assert.Null(submit(shown with { FontSize = 20 }));

        await Wait.Until(() => Saved.Font == new FontSettings(null, 20));
    }

    [Theory]
    [InlineData("Mock Serif")]
    [InlineData("Mock Mono\nlog.file=true")]
    [InlineData("file:///mock.ttf#Mock Mono")]
    public void A_font_that_cannot_be_used_changes_nothing(string family)
    {
        _ = new MainController(_view, _services.App);
        var (shown, submit) = Open();

        var error = submit(shown with { FontFamily = family, Theme = ThemeMode.Dark });

        Assert.Equal(Messages.Get(UiText.PreferencesBadFont), error);
        Assert.NotEqual(ThemeMode.Dark, _view.Theme);
    }

    /// <summary>A font of the settings file that is missing today does not stop another change.</summary>
    [Fact]
    public async Task A_missing_font_that_was_there_before_stays()
    {
        Assert.True(
            await _services.App.Settings.UpdateAsync(old => old with { Font = new("Mock Serif") })
        );
        _ = new MainController(_view, _services.App);
        var (shown, submit) = Open();
        Assert.Equal("Mock Serif", shown.FontFamily);
        Assert.True(_view.IsFontRefused);

        Assert.Null(submit(shown with { Theme = ThemeMode.Dark }));

        Assert.Equal(ThemeMode.Dark, _view.Theme);
    }

    [Fact]
    public void The_dialog_gets_the_installed_fonts()
    {
        _ = new MainController(_view, _services.App);

        Open();
        _services.Ui.RunUntil(() => _view.Dialog!.Fonts is not null);

        Assert.Equal(["Mock Mono"], _view.Dialog!.Fonts);
        Assert.False(_view.IsFontRefused);
    }

    [Fact]
    public async Task The_icon_in_the_previews_counts_from_the_start()
    {
        Assert.True(
            await _services.App.Settings.UpdateAsync(old => old with { PreviewIcon = true })
        );

        _ = new MainController(_view, _services.App);

        Assert.True(_view.PreviewIcon);
    }

    private (Preferences Shown, Func<Preferences, string?> Submit) Open()
    {
        _view.Choose(CommandId.Preferences);
        return _view.Preferences!.Value;
    }
}
