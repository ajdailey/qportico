using QPortico.App.Command;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Controller;

/// <summary>Pictures in the tabs of a window: the setting, hidden tabs and the notice.</summary>
public sealed class PictureSettingTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeMainView _view = new();
    private readonly MainController _controller;

    public PictureSettingTests() => _controller = new MainController(_view, _services.App);

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    [Fact]
    public async Task The_command_changes_open_tabs_new_ones_and_the_settings()
    {
        var (_, first) = await Open();
        var (_, second) = await Open();
        Assert.True(_view.Marks[CommandId.Pictures]);
        Assert.True(first.ShowsPictures);

        _view.Choose(CommandId.Pictures);

        Assert.False(_view.Marks[CommandId.Pictures]);
        await Wait.Until(() => !first.ShowsPictures && !second.ShowsPictures);
        // Whether the file is written by then or not.
        var (_, third) = await Open();
        Assert.False(third.ShowsPictures);
        await Wait.Until(() => !_services.App.Settings.Current.Pictures);

        _view.Choose(CommandId.Pictures);
        await Wait.Until(() => first.ShowsPictures && third.ShowsPictures);
        await Wait.Until(() => _services.App.Settings.Current.Pictures);
    }

    /// <summary>The file is written later than the command, and another window can change it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_tab_follows_the_window_and_not_the_file(bool shown)
    {
        if (!shown)
        {
            _view.Choose(CommandId.Pictures);
            await Wait.Until(() => !_services.App.Settings.Current.Pictures);
        }
        Assert.True(
            await _services.App.Settings.UpdateAsync(old => old with { Pictures = !shown })
        );

        var (_, emulator) = await Open();

        Assert.Equal(shown, _view.Marks[CommandId.Pictures]);
        Assert.Equal(shown, emulator.ShowsPictures);
    }

    [Fact]
    public async Task Only_the_tab_that_shows_keeps_its_pictures_and_a_closed_one_frees_them()
    {
        var (shell, emulator) = await Open();
        var picture = new FakePicture(10, 20, CellPixels.Standard);
        emulator.Pictures = [new PicturePlace(picture, 0, 0, 1, 1, 0, 0)];
        shell.Send("x");
        var first = _view.Sessions[0];
        _services.Ui.RunUntil(() => first.Frame?.Pictures is [{ Picture: not null }]);

        await Open();
        var second = _view.Sessions[1];
        // The frame made while the tab was hidden waits for it. It is hidden again until the worker made one.
        await Wait.Until(() =>
        {
            _view.Select(first);
            var isWithout = first.Frames.Any(frame => frame.Pictures is [{ Picture: null }]);
            if (!isWithout)
            {
                _view.Select(second);
            }
            return isWithout;
        });
        _services.Ui.RunUntil(() => first.Frame!.Pictures[0].Picture == picture);
        Assert.False(first.Bitmaps.IsClosed);

        _view.Choose(CommandId.CloseTab);

        Assert.True(first.Bitmaps.IsClosed);
        Assert.False(_view.Sessions[0].Bitmaps.IsClosed);
    }

    [Fact]
    public async Task Closing_the_window_frees_the_pictures_of_every_tab()
    {
        await Open();
        await Open();

        _view.CloseNow();

        Assert.All(_view.Sessions, tab => Assert.True(tab.Bitmaps.IsClosed));
    }

    /// <summary>It waits for a real second, the shortest time after which the notice may show.</summary>
    [Fact]
    public async Task A_picture_that_does_not_end_shows_a_notice_whose_button_shows_output_again()
    {
        var (shell, emulator) = await Open();
        var tab = _view.Sessions[0];

        shell.Send("picture;x");
        _services.Ui.RunUntil(() => tab.Message is not null);

        Assert.Equal(Messages.Get(UiText.SessionPictureArriving), tab.Message!.Text);
        Assert.Equal([MessageAction.ShowOutput], tab.Message.Actions);
        tab.Input.Choose(MessageAction.ShowOutput);
        _services.Ui.RunUntil(() => tab.Message is null);
        Assert.Contains("show output", emulator.Calls);
    }

    private async Task<(FakeShell Shell, FakeEmulator Emulator)> Open()
    {
        _controller.Open(new("river", null, 22));
        var tab = _view.Sessions[^1];
        var shell = await _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => tab.Message is null);
        return (shell, _services.Terminals.Next());
    }
}
