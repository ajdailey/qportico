using QPortico.App.Command;
using QPortico.App.Controller;

namespace QPortico.App.Tests.Controller;

/// <summary>The command that makes the left Option key work as Alt.</summary>
public sealed class LeftOptionSettingTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeMainView _view = new();

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    [Fact]
    public async Task The_command_changes_open_tabs_new_ones_and_the_settings()
    {
        var controller = new MainController(_view, _services.App);
        controller.Open(new("river", null, 22));
        controller.Open(new("river", null, 22));
        Assert.False(_view.Marks[CommandId.LeftOptionAsAlt]);
        Assert.All(_view.Sessions, tab => Assert.False(tab.LeftOptionAsAlt));

        _view.Choose(CommandId.LeftOptionAsAlt);

        Assert.True(_view.Marks[CommandId.LeftOptionAsAlt]);
        Assert.All(_view.Sessions, tab => Assert.True(tab.LeftOptionAsAlt));
        controller.Open(new("river", null, 22));
        Assert.True(_view.Sessions[2].LeftOptionAsAlt);
        await Wait.Until(() => _services.App.Settings.Current.LeftOptionAsAlt);

        _view.Choose(CommandId.LeftOptionAsAlt);
        Assert.All(_view.Sessions, tab => Assert.False(tab.LeftOptionAsAlt));
        await Wait.Until(() => !_services.App.Settings.Current.LeftOptionAsAlt);
    }

    [Fact]
    public async Task A_new_window_starts_with_the_saved_setting()
    {
        Assert.True(
            await _services.App.Settings.UpdateAsync(old => old with { LeftOptionAsAlt = true })
        );
        var controller = new MainController(_view, _services.App);

        controller.Open(new("river", null, 22));

        Assert.True(_view.Marks[CommandId.LeftOptionAsAlt]);
        Assert.True(_view.Sessions[0].LeftOptionAsAlt);
    }
}
