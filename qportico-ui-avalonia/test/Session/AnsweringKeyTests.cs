using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.Core.Ssh;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;
using QPortico.Ui.Session;

namespace QPortico.Ui.Tests.Session;

/// <summary>The repeats of a key that answered a question or closed a dialog do not reach the terminal.</summary>
public sealed class AnsweringKeyTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    private QuestionPanel? Question => _fixture.Session.Question;

    public void Dispose() => _fixture.Dispose();

    /// <summary>A program that waits for a key would take it.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter, "<Enter>")]
    [InlineData(PhysicalKey.Escape, "<Escape>")]
    public async Task A_key_that_answered_reaches_the_terminal_with_its_next_press(
        PhysicalKey key,
        string name
    )
    {
        var (shell, _) = await _fixture.Open();
        await Answer(key);

        Down(key);
        Down(key);
        // Another key shows that nothing came before it, and ends the hold.
        Down(PhysicalKey.Tab);
        Down(key);
        Down(key);

        await Wait.Until(() => shell.Input.EndsWith($"{name}{name}", StringComparison.Ordinal));
        Assert.Equal($"<Tab>{name}{name}", shell.Input);
    }

    [AvaloniaTheory]
    [InlineData("up")]
    [InlineData("away")]
    [InlineData("cmd")]
    [InlineData("lost")]
    public async Task A_key_that_answered_counts_again_after_its_release(string how)
    {
        var (shell, _) = await _fixture.Open();
        await Answer(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);

        switch (how)
        {
            case "up":
                Up(PhysicalKey.Enter);
                break;
            case "away":
                SetActive(false);
                SetActive(true);
                await Wait.Until(() => _fixture.Terminal.IsFocused);
                break;
            case "lost":
                _fixture.KeyClock.Now += HeldKey.Pause;
                break;
            default:
                Down(PhysicalKey.MetaLeft);
                Up(PhysicalKey.MetaLeft);
                break;
        }
        Down(PhysicalKey.Enter);

        Down(PhysicalKey.Enter);
        Down(PhysicalKey.Tab);

        await Wait.Until(() => shell.Input.EndsWith("<Tab>", StringComparison.Ordinal));
        Assert.Equal("<Enter><Enter><Tab>", shell.Input);
    }

    /// <summary>Alt alone opens the menu bar when it goes up. With another key in between it does not.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Space)]
    [InlineData(PhysicalKey.Enter)]
    public async Task The_release_of_Alt_does_not_open_the_menu_bar(PhysicalKey key)
    {
        await _fixture.Open();
        var menu = Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);
        var button = new Button();
        ((Panel)Window.FindControl<TextBlock>("EmptyText")!.Parent!).Children.Add(button);
        Window.UpdateLayout();
        Assert.True(button.Focus());

        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyPressQwerty(key, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(key, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Assert.False(menu.IsOpen);

        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Assert.True(menu.IsOpen);
        menu.Close();
    }

    /// <summary>As with the access key of a button. Some systems tell the text of a key apart from it.</summary>
    [AvaloniaFact]
    public async Task A_letter_that_answered_does_not_type()
    {
        var (shell, _) = await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        var asking = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });
        Down(PhysicalKey.X);
        WindowFixture.Click(Button("DeclineButton")!);
        Assert.Equal(SshTrust.No, await asking.Bounded());
        await Wait.Until(() => Question is null && _fixture.Terminal.IsFocused);

        Down(PhysicalKey.X);
        Window.KeyTextInput("x");
        Down(PhysicalKey.Tab);
        Window.KeyTextInput("y");

        await Wait.Until(() => shell.Input.EndsWith('y'));
        Assert.Equal("<Tab>y", shell.Input);
    }

    /// <summary>The host takes its time to open the shell, and the key is still down then.</summary>
    [AvaloniaFact]
    public async Task An_Enter_that_closed_the_connect_dialog_does_not_reach_the_terminal()
    {
        _fixture.Choose(CommandId.Connect);
        await Wait.Until(() => Window.OwnedWindows is [ConnectDialog { IsActive: true }]);
        var dialog = Window.OwnedWindows[0];
        await Wait.Until(() => dialog.FindControl<TextBox>("HostBox")!.IsFocused);
        dialog.KeyTextInput("river");
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Wait.Until(() => Window is { OwnedWindows.Count: 0, IsActive: true });
        var shell = await _fixture.Ssh.NextConnection().Shell;
        await Wait.Until(() => _fixture.Terminal.IsFocused);

        Down(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);
        Down(PhysicalKey.Tab);
        Down(PhysicalKey.Enter);

        await Wait.Until(() => shell.Input.EndsWith("<Enter>", StringComparison.Ordinal));
        Assert.Equal("<Tab><Enter>", shell.Input);
    }

    /// <summary>Answers a question with a key that stays down, and waits until the terminal has the focus.</summary>
    private async Task Answer(PhysicalKey key)
    {
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        var asking = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });
        Down(key);
        Assert.Equal(SshTrust.No, await asking.Bounded());
        await Wait.Until(() => Question is null && _fixture.Terminal.IsFocused);
    }

    private Task<SshTrust> AskHost() =>
        _fixture
            .Ssh.Questions.TrustHostAsync(
                new("river", 22, "ssh-ed25519", "SHA256:abc"),
                hasAuthority: false,
                CancellationToken.None
            )
            .AsTask();

    private Button? Button(string name) => Question?.FindControl<Button>(name);

    /// <summary>What the system tells the window.</summary>
    private void SetActive(bool isActive)
    {
        var window = Window.PlatformImpl!;
        (isActive ? window.Activated : window.Deactivated)!();
    }

    private void Down(PhysicalKey key) => Window.KeyPressQwerty(key, RawInputModifiers.None);

    private void Up(PhysicalKey key) => Window.KeyReleaseQwerty(key, RawInputModifiers.None);
}
