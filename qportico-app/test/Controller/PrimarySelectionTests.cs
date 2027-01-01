using QPortico.App.Command;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>The primary selection of Linux, apart from the clipboard.</summary>
public sealed class PrimarySelectionTests
{
    [Fact]
    public async Task On_Linux_selecting_copies_there_and_a_middle_click_pastes_from_there()
    {
        using var services = new Services(new LinuxTraits());
        var view = new FakeMainView { Clipboard = "clipboard" };
        var (tab, shell, emulator) = await Open(services, view);
        emulator.Selected = "selected";

        tab.Input.EndSelection();
        services.Ui.RunUntil(() => view.Primary == "selected");
        Assert.Null(view.Copied);
        emulator.Selected = "all";
        view.Choose(CommandId.SelectAll);
        services.Ui.RunUntil(() => view.Primary == "all");
        Assert.Contains("select all", emulator.Calls);

        tab.Input.MiddleClick();
        await Wait.Until(() => shell.Input == "all");
        view.Primary = "one\ntwo";
        tab.Input.MiddleClick();
        Assert.Equal(QuestionDefault.Decline, tab.Question!.Default);
        tab.Answer([]);
        await Wait.Until(() => shell.Input == "allone\ntwo");
        view.CloseNow();
    }

    [Fact]
    public async Task Elsewhere_only_commands_copy_and_paste()
    {
        using var services = new Services(new MacTraits());
        var view = new FakeMainView { Clipboard = "clipboard", Primary = "primary" };
        var (tab, shell, emulator) = await Open(services, view);
        emulator.Selected = "selected";

        tab.Input.EndSelection();
        tab.Input.MiddleClick();
        view.Choose(CommandId.SelectAll);
        view.Choose(CommandId.Copy);
        services.Ui.RunUntil(() => view.Copied == "selected");
        tab.Input.Type("end");
        await Wait.Until(() => shell.Input == "end");

        Assert.Equal("primary", view.Primary);
        view.CloseNow();
    }

    private static async Task<(FakeSessionView, FakeShell, FakeEmulator)> Open(
        Services services,
        FakeMainView view
    )
    {
        var controller = new MainController(view, services.App);
        controller.Open(Destination.Parse("river")!);
        var shell = await services.Ssh.NextConnection().Shell;
        services.Ui.RunUntil(() =>
            view.Enabled[CommandId.Copy] && view.Protection.Text is not null
        );
        return (view.Sessions[0], shell, services.Terminals.Next());
    }
}
