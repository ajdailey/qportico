using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Tests.Controller;

/// <summary>A window whose sessions read a configuration in memory and connect to a scripted host.</summary>
internal sealed class ConfigScene : IDisposable
{
    private readonly MainController _controller;

    internal ConfigScene() => _controller = new MainController(View, Services.App);

    internal Services Services { get; } = new();

    internal FakeMainView View { get; } = new();

    internal FakeSessionView Tab => View.Sessions[^1];

    internal string Text => Tab.Message?.Text ?? "";

    internal void Open(string destination = "x") =>
        _controller.Open(Destination.Parse(destination)!);

    internal void OpenUntilError()
    {
        Open();
        Until(() => Tab.Message?.Severity == MessageSeverity.Error);
    }

    internal void Until(Func<bool> condition) => Services.Ui.RunUntil(condition);

    internal void Connect(string destination = "x")
    {
        Open(destination);
        UntilConnected();
    }

    /// <summary>Waits for the login. The message of the login shows then, and tunnels can still follow.</summary>
    internal void UntilConnected() => Until(() => View.Protection.Text is not null);

    /// <summary>Ends the program of the oldest connection that has not been taken.</summary>
    internal void End()
    {
        var shell = Services.Ssh.NextConnection().Shell;
        // Nothing runs on the UI thread for it, so Until could wait for a task that never comes.
        shell.GetAwaiter().GetResult().End(null);
        Until(() => Text.StartsWith(Messages.Get(UiText.SessionEnded), StringComparison.Ordinal));
    }

    public void Dispose()
    {
        View.CloseNow();
        Services.Dispose();
    }
}
