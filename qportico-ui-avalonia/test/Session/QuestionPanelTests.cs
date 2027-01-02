using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;
using QPortico.Ui.Session;
using QPortico.Ui.Tests.Secrets;

namespace QPortico.Ui.Tests.Session;

/// <summary>The fields of a question, secret and open ones side by side.</summary>
public sealed class QuestionPanelTests : IDisposable
{
    private readonly SecretBuffers _buffers = new();
    private readonly List<IReadOnlyList<SecretText>?> _answers = [];
    private readonly QuestionPanel _panel;
    private readonly Window _window;

    public QuestionPanelTests()
    {
        var form = new QuestionForm("Mock", UiText.ButtonConnect, UiText.ButtonCancel)
        {
            Fields = [new("_User:", false), new("_Password:", true), new("_Token:", true)],
        };
        _panel = new QuestionPanel(form, _answers.Add, () => { });
        _window = new Window
        {
            Width = 500,
            Height = 400,
            Content = _panel,
        };
        _window.Show();
        _window.UpdateLayout();
    }

    private SecretField Password => Assert.IsType<SecretField>(_panel.Fields[1].Box);

    public void Dispose()
    {
        _window.Close();
        _buffers.Dispose();
    }

    [AvaloniaFact]
    public void Enter_hands_over_every_answer_and_clears_the_secret_ones()
    {
        AccessKeys.CheckControls(_panel);
        Assert.IsType<TextBox>(_panel.Fields[0].Box);
        for (var field = 0; field < 3; field++)
        {
            _panel.Fields[field].Box.Focus();
            _window.KeyTextInput($"mock{field}");
        }

        Enter();

        var answers = Assert.Single(_answers)!;
        Assert.Equal(["mock0", "mock1", "mock2"], answers.Select(answer => answer.Span.ToString()));
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
        _buffers.CheckCleared();
    }

    [AvaloniaFact]
    public void Escape_declines_and_the_owner_clears_the_fields()
    {
        Password.Focus();
        _window.KeyTextInput("mock");

        _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        _panel.Clear();

        Assert.Null(Assert.Single(_answers));
        _buffers.CheckCleared();
    }

    [AvaloniaFact]
    public async Task A_notice_tells_what_was_refused_until_the_text_changes()
    {
        Password.Focus();
        await Password.PasteAsync(() => Task.FromResult<string?>("a\nb")).Bounded();
        Assert.Equal(Messages.Get(UiText.SecretSeveralLines), Notice);
        _window.KeyTextInput("a");
        Assert.Null(Notice);
        await Password.PasteAsync(() => Task.FromResult<string?>("a\tb")).Bounded();
        Assert.Equal(Messages.Get(UiText.SecretControlCharacter), Notice);

        await Password
            .PasteAsync(() => Task.FromException<string?>(new InvalidOperationException()))
            .Bounded();
        Assert.Equal(Messages.Get(UiText.SecretClipboardFailed), Notice);
        _window.KeyTextInput(new string('m', Password.LargestLength));
        Assert.Equal(Messages.Format(UiText.SecretTooLong, Password.LargestLength), Notice);

        _window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.None);
        _window.KeyTextInput("A");
        Assert.Equal(Messages.Get(UiText.SecretCapsLock), Notice);
    }

    [AvaloniaFact]
    public async Task Characters_the_user_cannot_see_are_named_while_they_are_there()
    {
        Password.Focus();
        await Password.PasteAsync(() => Task.FromResult<string?>("mock\u200B")).Bounded();
        Assert.Equal(Messages.Get(UiText.SecretInvisible), Notice);
        await Password.PasteAsync(() => Task.FromResult<string?>("a\nb")).Bounded();
        Assert.Equal(
            $"{Messages.Get(UiText.SecretSeveralLines)}\n{Messages.Get(UiText.SecretInvisible)}",
            Notice
        );
        _window.KeyTextInput("a");
        Assert.Equal(Messages.Get(UiText.SecretInvisible), Notice);

        _window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        _window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        Assert.Null(Notice);
    }

    [AvaloniaFact]
    public async Task Enter_waits_for_every_paste()
    {
        var (first, second) = (
            new TaskCompletionSource<string?>(),
            new TaskCompletionSource<string?>()
        );
        var other = Assert.IsType<SecretField>(_panel.Fields[2].Box);
        Password.Focus();
        var pastes = Task.WhenAll(
            Password.PasteAsync(() => first.Task),
            other.PasteAsync(() => second.Task)
        );

        Enter();
        Enter();
        Assert.Empty(_answers);
        first.SetResult("mock1");
        await Wait.Until(() => !Password.IsEmpty);
        Assert.Empty(_answers);
        second.SetResult("mock2");
        await pastes.Bounded();

        var answers = Assert.Single(_answers)!;
        Assert.Equal(["", "mock1", "mock2"], answers.Select(answer => answer.Span.ToString()));
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    /// <summary>The paste would send what the user typed so far.</summary>
    [AvaloniaTheory]
    [InlineData("open")]
    [InlineData("secret")]
    [InlineData("same")]
    [InlineData("delete")]
    [InlineData("paste")]
    [InlineData("accessibility")]
    public async Task An_edit_after_enter_ends_the_wait_for_a_paste(string edit)
    {
        var other = Assert.IsType<SecretField>(_panel.Fields[2].Box);
        Assert.True(other.Load("mock"));
        var clipboard = new TaskCompletionSource<string?>();
        Password.Focus();
        var paste = Password.PasteAsync(() => clipboard.Task);
        Enter();

        switch (edit)
        {
            case "open":
                _panel.Fields[0].Box.Focus();
                _window.KeyTextInput("h");
                break;
            case "secret":
                other.Focus();
                _window.KeyTextInput("h");
                break;
            case "same":
                _window.KeyTextInput("h");
                break;
            case "delete":
                other.Focus();
                _window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
                break;
            case "paste":
                await other.PasteAsync(() => Task.FromResult<string?>("h")).Bounded();
                break;
            default:
                other.Clear();
                ControlAutomationPeer
                    .CreatePeerForElement(other)
                    .GetProvider<IValueProvider>()!
                    .SetValue("h");
                break;
        }
        clipboard.SetResult("mock");
        await paste.Bounded();

        Assert.Empty(_answers);
        Password.Focus();
        Enter();
        foreach (var answer in Assert.Single(_answers)!)
        {
            answer.Dispose();
        }
    }

    /// <summary>A key that changes no text, such as Tab, leaves the wait as it is.</summary>
    [AvaloniaFact]
    public async Task Another_field_can_get_the_focus_while_enter_waits()
    {
        var clipboard = new TaskCompletionSource<string?>();
        Password.Focus();
        var paste = Password.PasteAsync(() => clipboard.Task);
        Enter();

        _window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        _window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        clipboard.SetResult("mock");
        await paste.Bounded();

        foreach (var answer in Assert.Single(_answers)!)
        {
            answer.Dispose();
        }
    }

    [AvaloniaFact]
    public async Task Clear_empties_every_field_also_when_a_handler_fails()
    {
        var other = Assert.IsType<SecretField>(_panel.Fields[2].Box);
        _panel.Fields[0].Box.Focus();
        _window.KeyTextInput("mock");
        Assert.True(Password.Load("mock"));
        Assert.True(other.Load("mock"));
        var clipboard = new TaskCompletionSource<string?>();
        var paste = Password.PasteAsync(() => clipboard.Task);
        Password.Focus();
        Enter();
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        Password.Changed += broken;

        Assert.Throws<InvalidOperationException>(_panel.Clear);

        Password.Changed -= broken;
        Assert.Equal((true, true), (Password.IsEmpty, other.IsEmpty));
        Assert.Equal("", Assert.IsType<TextBox>(_panel.Fields[0].Box).Text ?? "");
        _buffers.CheckCleared();
        // It would be sent with the Enter from before.
        await Password.PasteAsync(() => Task.FromResult<string?>("later")).Bounded();
        clipboard.SetResult("late");
        await paste.Bounded();
        Assert.Empty(_answers);
    }

    [AvaloniaTheory]
    [InlineData("a\nb")]
    [InlineData(null)]
    public async Task Enter_sends_nothing_after_a_paste_that_brought_nothing(string? text)
    {
        var clipboard = new TaskCompletionSource<string?>();
        Password.Focus();
        var paste = Password.PasteAsync(() => clipboard.Task);

        Enter();
        clipboard.SetResult(text);
        await paste.Bounded();

        Assert.Empty(_answers);
        await Password.PasteAsync(() => Task.FromResult<string?>("later")).Bounded();
        Assert.Empty(_answers);
        Enter();
        Assert.Single(_answers);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Clear_and_escape_end_the_wait_for_a_paste(bool escape)
    {
        var clipboard = new TaskCompletionSource<string?>();
        Password.Focus();
        var paste = Password.PasteAsync(() => clipboard.Task);

        Enter();
        if (escape)
        {
            _window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.Null(Assert.Single(_answers));
        }
        else
        {
            Password.Clear();
            await Password.PasteAsync(() => Task.FromResult<string?>("later")).Bounded();
        }
        // It would be sent with the Enter from before.
        clipboard.SetResult("mock");
        await paste.Bounded();

        Assert.Equal(escape ? 1 : 0, _answers.Count);
    }

    [AvaloniaFact]
    public void An_answer_that_cannot_be_completed_keeps_no_part()
    {
        Password.Focus();
        _window.KeyTextInput("mock");
        SecretText? part = null;
        var fields = Assert.IsType<List<AnswerField>>(_panel.Fields);
        var first = fields[1];
        fields[1] = first with { Take = () => part = first.Take() };
        var other = Assert.IsType<SecretField>(fields[2].Box);
        Assert.True(other.Load("mock"));
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        other.Changed += broken;

        Assert.Throws<InvalidOperationException>(Enter);

        other.Changed -= broken;
        Assert.Empty(_answers);
        Assert.NotNull(part);
        Assert.Throws<ObjectDisposedException>(() => part.Span.Length);
        _buffers.CheckCleared();
    }

    /// <summary>The first answer is lost, so the next Enter would send an incomplete one.</summary>
    [AvaloniaFact]
    public void An_answer_that_fails_in_the_middle_empties_the_other_fields()
    {
        var other = Assert.IsType<SecretField>(_panel.Fields[2].Box);
        Assert.True(Password.Load("mock"));
        Assert.True(other.Load("mock"));
        Password.Focus();
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        Password.Changed += broken;

        Assert.Throws<InvalidOperationException>(Enter);

        Password.Changed -= broken;
        Assert.True(other.IsEmpty);
        Assert.Empty(_answers);
        _buffers.CheckCleared();
    }

    [AvaloniaFact]
    public async Task The_edit_menu_works_on_the_last_field()
    {
        await _window.Clipboard!.SetTextAsync("mock");
        Password.Focus();
        var field = _panel.EditField!;
        Assert.Same(Password, field.Box);

        field.Paste();
        await Wait.Until(() => !Password.IsEmpty);
        await _window.Clipboard!.SetTextAsync("before");
        field.SelectAll();
        field.Copy();
        Assert.Equal("before", await _window.Clipboard!.TryGetTextAsync());

        using var taken = field.Take();
        Assert.Equal("mock", taken.Span);
    }

    private void Enter()
    {
        _window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        _window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
    }

    private string? Notice =>
        Password
            .GetVisualParent()!
            .GetVisualChildren()
            .OfType<LiveArea>()
            .Where(area => area.IsOpen)
            .Select(area => ((TextBlock)area.Child!).Text)
            .SingleOrDefault();
}
