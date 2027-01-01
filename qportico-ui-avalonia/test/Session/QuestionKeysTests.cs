using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.Core.Ssh;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Session;

namespace QPortico.Ui.Tests.Session;

/// <summary>A held key repeats. In a question only its first press counts, and only when it came there.</summary>
public sealed class QuestionKeysTests : IDisposable
{
    private readonly WindowFixture _fixture = new();
    private readonly List<string?> _passwords = [];

    private MainWindow Window => _fixture.Window;

    private QuestionPanel? Question => _fixture.Session.Question;

    public void Dispose() => _fixture.Dispose();

    /// <summary>The password is wrong, so the question comes again while Enter is down.</summary>
    [AvaloniaFact]
    public async Task A_held_Enter_answers_one_question()
    {
        AskPasswords();
        _fixture.Controller.Open(new("river", null));
        await PasswordFocused(1);
        Window.KeyTextInput("mock");

        Down(PhysicalKey.Enter);
        await PasswordFocused(2);
        Down(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);

        Assert.NotNull(Question);
        Up(PhysicalKey.Enter);
        Window.KeyTextInput("other");
        Down(PhysicalKey.Enter);
        await Wait.Until(() => _passwords.Count == 2);
        Assert.Equal(["mock", "other"], _passwords);
    }

    /// <summary>The terminal gets every repeat until the question has the focus.</summary>
    [AvaloniaFact]
    public async Task An_Enter_held_in_the_terminal_does_not_answer()
    {
        var (shell, _) = await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Down(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);
        await Wait.Until(() => shell.Input == "<Enter><Enter><Enter>");
        AskPasswords();
        using var end = new CancellationTokenSource();
        var asking = _fixture.Ssh.Login(_fixture.Ssh.Questions, end.Token);
        await PasswordFocused(1);

        Down(PhysicalKey.Enter);

        Assert.NotNull(Question);
        Up(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);
        await Wait.Until(() => _passwords.Count == 1);
        Up(PhysicalKey.Enter);
        await PasswordFocused(2);
        await end.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking.Bounded());
        Assert.Equal("<Enter><Enter><Enter>", shell.Input);
    }

    /// <summary>The dialog closes with the press, and a quick host asks before the first repeat.</summary>
    [AvaloniaFact]
    public async Task An_Enter_held_since_the_connect_dialog_does_not_answer()
    {
        AskPasswords();
        _fixture.Choose(CommandId.Connect);
        await Wait.Until(() => Window.OwnedWindows is [ConnectDialog { IsActive: true }]);
        var dialog = Window.OwnedWindows[0];
        await Wait.Until(() => dialog.FindControl<TextBox>("HostBox")!.IsFocused);
        dialog.KeyTextInput("river");
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Wait.Until(() => Window is { OwnedWindows.Count: 0, IsActive: true });
        await PasswordFocused(1);

        Down(PhysicalKey.Enter);

        Assert.NotNull(Question);
        Up(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);
        await Wait.Until(() => _passwords.Count == 1);
    }

    /// <summary>A program in the terminal uses Escape too.</summary>
    [AvaloniaFact]
    public async Task An_Escape_held_in_the_terminal_does_not_decline()
    {
        await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Down(PhysicalKey.Escape);
        var asking = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });

        Down(PhysicalKey.Escape);

        Assert.NotNull(Question);
        Assert.False(asking.IsCompleted);
        Up(PhysicalKey.Escape);
        Down(PhysicalKey.Escape);
        Assert.Equal(SshTrust.No, await asking.Bounded());
    }

    [AvaloniaFact]
    public async Task A_held_Escape_declines_one_question()
    {
        await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        var first = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });
        Down(PhysicalKey.Escape);
        Assert.Equal(SshTrust.No, await first.Bounded());
        var second = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });

        Down(PhysicalKey.Escape);

        Assert.NotNull(Question);
        Assert.False(second.IsCompleted);
        Up(PhysicalKey.Escape);
        Down(PhysicalKey.Escape);
        Assert.Equal(SshTrust.No, await second.Bounded());
    }

    /// <summary>The button that refuses has the focus. Space presses it when it goes up.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task A_key_held_in_the_terminal_presses_no_button(PhysicalKey key)
    {
        await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Down(key);
        var asking = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });

        Down(key);
        Up(key);

        Assert.NotNull(Question);
        Assert.False(asking.IsCompleted);
        Down(key);
        Up(key);
        Assert.Equal(SshTrust.No, await asking.Bounded());
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task A_key_held_on_a_button_presses_it_once(PhysicalKey key)
    {
        await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        var first = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });
        var question = Question;

        Down(key);
        Down(key);
        if (key == PhysicalKey.Space)
        {
            Assert.Same(question, Question);
            Up(key);
        }
        Assert.Equal(SshTrust.No, await first.Bounded());
        if (key == PhysicalKey.Space)
        {
            return;
        }
        var second = AskHost();
        await Wait.Until(() => Button("DeclineButton") is { IsFocused: true });
        Down(key);
        Assert.NotNull(Question);
        Assert.False(second.IsCompleted);
        Up(key);
        Down(key);
        Assert.Equal(SshTrust.No, await second.Bounded());
    }

    /// <summary>Another program saw the key go up.</summary>
    [AvaloniaFact]
    public async Task A_release_outside_the_window_leaves_the_next_press()
    {
        AskPasswords();
        _fixture.Controller.Open(new("river", null));
        await PasswordFocused(1);
        Down(PhysicalKey.Enter);
        await PasswordFocused(2);
        SetActive(false);
        SetActive(true);
        await PasswordFocused(2);

        Down(PhysicalKey.Enter);

        await Wait.Until(() => _passwords.Count == 2);
    }

    /// <summary>macOS tells no release of a key while Cmd is down.</summary>
    [AvaloniaFact]
    public async Task A_release_behind_Cmd_leaves_the_next_press()
    {
        AskPasswords();
        _fixture.Controller.Open(new("river", null));
        await PasswordFocused(1);
        Down(PhysicalKey.MetaLeft);
        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Meta);
        Up(PhysicalKey.MetaLeft);
        Assert.Empty(_passwords);

        Down(PhysicalKey.Enter);

        await Wait.Until(() => _passwords.Count == 1);
    }

    /// <summary>An input method takes Enter to end its text. The press after it answers.</summary>
    [AvaloniaFact]
    public async Task An_Enter_for_the_input_method_leaves_the_next_press()
    {
        AskPasswords();
        _fixture.Controller.Open(new("river", null));
        await PasswordFocused(1);

        Window.KeyPress(
            Key.ImeProcessed,
            RawInputModifiers.None,
            PhysicalKey.Enter,
            keySymbol: null
        );
        // Held on after the text has ended.
        Down(PhysicalKey.Enter);
        Assert.Empty(_passwords);
        Assert.NotNull(Question);
        Up(PhysicalKey.Enter);
        Down(PhysicalKey.Enter);

        await Wait.Until(() => _passwords.Count == 1);
    }

    /// <summary>Asks for a password again after each one, as after a wrong one.</summary>
    private void AskPasswords() =>
        _fixture.Ssh.Login = async (questions, cancel) =>
        {
            for (var attempt = 1; ; attempt++)
            {
                using var password = await questions.PasswordAsync(attempt, cancel);
                _passwords.Add(password!.Span.ToString());
            }
        };

    /// <summary>Waits until the question after the earlier answers has the focus.</summary>
    private Task PasswordFocused(int attempt) =>
        Wait.Until(() =>
            _passwords.Count == attempt - 1 && Question is { Fields: [{ Box.IsFocused: true }] }
        );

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
