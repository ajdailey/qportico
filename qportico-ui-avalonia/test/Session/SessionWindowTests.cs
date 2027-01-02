using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.App.Theme;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Terminal;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;
using QPortico.Ui.Session;
using QPortico.Ui.Tests.Secrets;

namespace QPortico.Ui.Tests.Session;

/// <summary>Sessions in the main window: tabs, questions, dialogs and shortcuts.</summary>
public sealed class SessionWindowTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task The_trail_names_posted_tasks_and_frames()
    {
        await _fixture.Open();

        Assert.Contains("session-update", _fixture.Activity.Trail());
        Assert.Contains("session-frame", _fixture.Activity.Trail());
    }

    [AvaloniaFact]
    public async Task Connect_opens_a_tab_with_the_focus_in_the_terminal()
    {
        _fixture.Choose(CommandId.Connect);
        var dialog = await Dialog<ConnectDialog>();
        AccessKeys.CheckControls(dialog);
        // Something typed would win over the configuration file.
        Assert.Equal("", dialog.FindControl<TextBox>("UserBox")!.Text);
        Assert.Equal("", dialog.FindControl<TextBox>("PortBox")!.Text);
        await Wait.Until(() => dialog.FindControl<TextBox>("HostBox")!.IsFocused);

        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(
            Messages.Get(UiText.ConnectBadHost),
            dialog.FindControl<TextBlock>("ErrorText")!.Text
        );
        dialog.KeyTextInput("river");
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await Wait.Until(() => Window.OwnedWindows.Count == 0);
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        // The user name comes after the configuration file has been read.
        await Wait.Until(() => _fixture.Session.Tab.Title == "me@river");
        Assert.Equal("Terminal, me@river", AutomationProperties.GetName(_fixture.Terminal));
        Assert.False(Window.FindControl<TextBlock>("EmptyText")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task Connect_saves_the_host_and_then_closes()
    {
        _fixture.Choose(CommandId.Connect);
        var dialog = await Dialog<ConnectDialog>();
        var save = dialog.FindControl<CheckBox>("SaveBox")!;
        var name = dialog.FindControl<TextBox>("NameBox")!;
        Assert.False(save.IsChecked);
        Assert.False(name.IsEffectivelyVisible);
        dialog.FindControl<TextBox>("HostBox")!.Text = "ann@river";

        save.IsChecked = true;
        dialog.UpdateLayout();
        Assert.True(name.IsEffectivelyVisible);
        Assert.Equal("river", name.Text);
        AccessKeys.CheckControls(dialog);
        name.Text = "River";
        WindowFixture.Click(dialog.FindControl<Button>("ConnectButton")!);
        Assert.False(dialog.FindControl<Button>("ConnectButton")!.IsEnabled);

        await Wait.Until(() => Window.OwnedWindows.Count == 0);
        await Wait.Until(() => _fixture.Session.Tab.Title == "River");
    }

    [AvaloniaFact]
    public async Task Enter_does_not_trust_an_unknown_host()
    {
        SshTrust? trusted = null;
        _fixture.Ssh.Login = async (questions, cancel) =>
            trusted = await questions.TrustHostAsync(FakeKey, hasAuthority: false, cancel);
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        Window.UpdateLayout();
        AccessKeys.CheckControls(question);
        Assert.Equal("SHA256:abc", question.FindControl<SelectableTextBlock>("QuoteText")!.Text);
        await Wait.Until(() => question.FindControl<Button>("DeclineButton")!.IsFocused);

        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await Wait.Until(() => trusted is not null);
        Assert.Equal(SshTrust.No, trusted);
        Assert.Null(_fixture.Session.Question);
        Assert.True(_fixture.Terminal.IsFocused);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public async Task No_quick_key_starts_a_program(PhysicalKey key)
    {
        bool? allowed = null;
        var program = new SshProgram("/bin/mock", ["flag word"])
        {
            Folder = "/",
            Environment = new Dictionary<string, string>(),
            Line = "mock 'flag word'",
            Source = new ConfigSource("mock", 7, IsSystem: false),
        };
        _fixture.Ssh.Login = async (questions, cancel) =>
            allowed = await questions.AllowProgramAsync(program, cancel);
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        Window.UpdateLayout();
        AccessKeys.CheckControls(question);
        Assert.Equal(
            "mock 'flag word'",
            question.FindControl<SelectableTextBlock>("QuoteText")!.Text
        );
        var second = question.FindControl<SelectableTextBlock>("SecondQuoteText")!;
        Assert.Equal("/bin/mock \"flag word\"", second.Text);
        Assert.True(second.IsEffectivelyVisible);
        await Wait.Until(() => question.FindControl<Button>("DeclineButton")!.IsFocused);

        Window.KeyPressQwerty(key, RawInputModifiers.None);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);

        await Wait.Until(() => allowed is not null);
        Assert.False(allowed);
    }

    /// <summary>The warning takes no quick answer: Enter does nothing until a button has the focus.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Escape, RawInputModifiers.None, SshTrust.No)]
    [InlineData(PhysicalKey.O, RawInputModifiers.Alt, SshTrust.Once)]
    [InlineData(PhysicalKey.T, RawInputModifiers.Alt, SshTrust.Always)]
    public async Task The_warning_about_another_key_has_no_default_button(
        PhysicalKey key,
        RawInputModifiers modifiers,
        SshTrust answer
    )
    {
        SshTrust? trusted = null;
        _fixture.Ssh.Login = async (questions, cancel) =>
            trusted = await questions.TrustOtherKeyAsync(new(FakeKey, [FakeKey], null), cancel);
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question?.IsFocused == true);
        var question = _fixture.Session.Question!;
        Window.UpdateLayout();
        AccessKeys.CheckControls(question);
        Assert.DoesNotContain(question.GetVisualDescendants().OfType<Button>(), button =>
            button.Classes.Contains("accent") || button.IsFocused
        );

        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Same(question, _fixture.Session.Question);

        if (modifiers == RawInputModifiers.Alt)
        {
            Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        }
        Window.KeyPressQwerty(key, modifiers);

        await Wait.Until(() => trusted is not null);
        Assert.Equal(answer, trusted);
        Assert.Null(_fixture.Session.Question);
    }

    /// <summary>
    /// The question comes while the user types. Every key goes to the terminal, those that press a button or choose
    /// one included.
    /// </summary>
    [AvaloniaFact]
    public async Task No_typed_key_answers_a_question_about_the_agent()
    {
        await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        var asking = _fixture
            .Ssh.Questions.AllowAgentUseAsync(
                new(new("ssh-ed25519", "SHA256:abc"), "key", new SshUnknownSigning()),
                CancellationToken.None
            )
            .AsTask();
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        Window.UpdateLayout();

        foreach (
            var key in (PhysicalKey[])
                [
                    PhysicalKey.Tab,
                    PhysicalKey.Space,
                    PhysicalKey.Tab,
                    PhysicalKey.Enter,
                    PhysicalKey.Escape,
                ]
        )
        {
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }
        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Alt);
        Window.KeyPressQwerty(PhysicalKey.R, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        Assert.Same(question, _fixture.Session.Question);
        Assert.True(_fixture.Terminal.IsFocused);
        Assert.False(asking.IsCompleted);
        // The same when the user comes back to the tab.
        _fixture.Session.FocusInput();
        Assert.True(_fixture.Terminal.IsFocused);

        WindowFixture.Click(question.FindControl<Button>("DeclineButton")!);

        Assert.False(await asking.Bounded());
        Assert.Null(_fixture.Session.Question);
    }

    /// <summary>The login would wait forever for the answer.</summary>
    [AvaloniaFact]
    public async Task A_question_goes_away_also_when_a_handler_of_its_field_fails()
    {
        using var failures = new LateFailures();
        var ended = false;
        _fixture.Ssh.Login = async (questions, cancel) =>
        {
            try
            {
                Assert.Null(await questions.PasswordAsync(1, cancel));
            }
            finally
            {
                ended = true;
            }
        };
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        await Wait.Until(() => question.Fields[0].Box.IsFocused);
        var field = Assert.IsType<SecretField>(Assert.Single(question.Fields).Box);
        Window.KeyTextInput("mock");
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        field.Changed += broken;

        Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);

        await Wait.Until(() => ended);
        Assert.Null(_fixture.Session.Question);
        Assert.False(question.IsAttachedToVisualTree());
        Assert.True(field.IsEmpty);
        await Wait.Until(() => failures.Count == 1);
        field.Changed -= broken;
    }

    /// <summary>Removing the panel moves the focus, before the other fields have left.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_question_is_cleared_also_when_a_handler_of_the_focus_fails(bool answer)
    {
        var ended = false;
        SecretText? password = null;
        _fixture.Ssh.Login = async (questions, cancel) =>
        {
            try
            {
                password = await questions.NewPasswordAsync("", 1, cancel);
            }
            finally
            {
                ended = true;
            }
        };
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        await Wait.Until(() => question.Fields[0].Box.IsFocused);
        var fields = question.Fields.Select(field => (SecretField)field.Box).ToList();
        Assert.All(fields, field => Assert.True(field.Enter("mock")));
        fields[0].LostFocus += (_, _) => throw new InvalidOperationException("broken");

        Assert.Throws<InvalidOperationException>(() =>
            Window.KeyPressQwerty(
                answer ? PhysicalKey.Enter : PhysicalKey.Escape,
                RawInputModifiers.None
            )
        );

        Assert.All(fields, field => Assert.True(field.IsEmpty));
        await Wait.Until(() => ended);
        Assert.Equal(answer ? "mock" : null, password?.Span.ToString());
        password?.Dispose();
        Assert.Null(_fixture.Session.Question);
    }

    /// <summary>A lock ends the question without an answer.</summary>
    [AvaloniaFact]
    public async Task A_lock_clears_every_field_also_when_a_handler_of_the_focus_fails()
    {
        _fixture.Ssh.Login = async (questions, cancel) =>
            await questions.NewPasswordAsync("", 1, cancel);
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        await Wait.Until(() => question.Fields[0].Box.IsFocused);
        var fields = question.Fields.Select(field => (SecretField)field.Box).ToList();
        Assert.All(fields, field => Assert.True(field.Enter("mock")));
        fields[0].LostFocus += (_, _) => throw new InvalidOperationException("broken");

        Assert.Throws<InvalidOperationException>(_fixture.Session.EndQuestion);

        Assert.All(fields, field => Assert.True(field.IsEmpty));
    }

    [AvaloniaFact]
    public async Task A_password_is_hidden_and_leaves_the_field_with_the_answer()
    {
        SecretText? password = null;
        _fixture.Ssh.Login = async (questions, cancel) =>
            password = await questions.PasswordAsync(1, cancel);
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        Window.UpdateLayout();
        AccessKeys.CheckControls(question);
        await Wait.Until(() => question.Fields[0].Box.IsFocused);
        var field = Assert.IsType<SecretField>(Assert.Single(question.Fields).Box);
        Assert.False(field.IsShown);

        Window.KeyTextInput("secret");
        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await Wait.Until(() => password is not null);
        Assert.Equal("secret", password!.Span);
        password.Dispose();
        Assert.True(field.IsEmpty);
    }

    [AvaloniaFact]
    public async Task A_new_password_is_typed_twice_into_hidden_fields()
    {
        SecretText? password = null;
        _fixture.Ssh.Login = async (questions, cancel) =>
            password = await questions.NewPasswordAsync("", 1, cancel);
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        var question = _fixture.Session.Question!;
        Window.UpdateLayout();
        AccessKeys.CheckControls(question);
        Assert.Equal(2, question.Fields.Count);

        foreach (var field in question.Fields)
        {
            Assert.IsType<SecretField>(field.Box).Focus();
            Window.KeyTextInput("mock");
        }
        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await Wait.Until(() => password is not null);
        Assert.Equal("mock", password!.Span);
        password.Dispose();
        Assert.All(question.Fields, field => Assert.True(((SecretField)field.Box).IsEmpty));
    }

    [AvaloniaFact]
    public async Task A_question_in_a_hidden_tab_does_not_take_keys_or_the_focus()
    {
        _fixture.Ssh.Login = async (questions, cancel) =>
        {
            await questions.PasswordAsync(1, cancel);
        };
        _fixture.Controller.Open(new("first", null));
        var first = _fixture.Session;
        await Wait.Until(() => first.Question is not null);
        await Wait.Until(() => first.Question!.Fields[0].Box.IsFocused);
        _fixture.Ssh.Login = (_, _) => Task.CompletedTask;
        var (shell, _) = await _fixture.Open("second");
        Assert.True(_fixture.Terminal.IsFocused);

        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await Wait.Until(() => shell.Input == "<Enter>");
        Assert.NotNull(first.Question);
        Shortcut(PhysicalKey.PageUp);
        Assert.Same(first, _fixture.Session);
        await Wait.Until(() => first.Question!.Fields[0].Box.IsFocused);
    }

    [AvaloniaFact]
    public async Task The_host_cannot_put_access_keys_in_labels()
    {
        _fixture.Ssh.Login = async (questions, cancel) =>
            await questions.AnswerAsync(
                new SshInteractiveRequest("", "", [new SshInteractiveQuestion("_File a_b", true)]),
                cancel
            );
        _fixture.Controller.Open(new("ri_ver", null));
        await Wait.Until(() => _fixture.Session.Question is not null);
        Window.UpdateLayout();

        var label = _fixture.Session.Question!.GetVisualDescendants().OfType<Label>().Single();
        Assert.Equal("_File a_b", Assert.IsType<TextBlock>(label.Content).Text);
        Assert.Empty(label.GetVisualDescendants().OfType<AccessText>());
        Assert.Equal("me@ri_ver", _fixture.Session.Tab.Title);
        Assert.Empty(_fixture.Session.Tab.GetVisualDescendants().OfType<AccessText>());
    }

    [AvaloniaFact]
    public async Task The_program_s_title_shows_as_it_is()
    {
        var (shell, _) = await _fixture.Open();

        shell.Send("title:db_server;");

        await Wait.Until(() => _fixture.Session.Tab.Title == "db_server");
        Assert.Equal("db_server - QPortico", Window.Title);
    }

    [AvaloniaFact]
    public async Task Zoom_keys_and_the_wheel_change_every_tab_and_send_nothing()
    {
        var (first, _) = await _fixture.Open("first");
        var firstView = _fixture.Session;
        var (second, _) = await _fixture.Open("second");
        var height = _fixture.Terminal.Font!.PixelHeight;

        Shortcut(PhysicalKey.Equal);
        Shortcut(PhysicalKey.Equal, RawInputModifiers.Shift);
        Window.MouseWheel(new(300, 300), new(0, 6), RawInputModifiers.Control);

        Assert.True(_fixture.Terminal.Font!.PixelHeight > height);
        Assert.Equal(_fixture.Terminal.Font!.Size, firstView.Terminal!.Font!.Size);
        Shortcut(PhysicalKey.Digit0);
        Assert.Equal(height, _fixture.Terminal.Font!.PixelHeight);
        Shortcut(PhysicalKey.Minus);
        Assert.True(_fixture.Terminal.Font!.PixelHeight < height);

        // Ctrl+_ is the program's.
        Shortcut(PhysicalKey.Minus, RawInputModifiers.Shift);
        await Wait.Until(() => second.Input.Length > 0);
        Assert.Equal("<Character>", second.Input);
        Assert.Equal("", first.Input);
    }

    [AvaloniaFact]
    public async Task The_host_gets_the_size_a_burst_of_zoom_steps_ends_with()
    {
        var (shell, _) = await _fixture.Open();
        var before = _fixture.Terminal.Cells!.Value;

        Window.MouseWheel(new(300, 300), new(0, 1), RawInputModifiers.Control);
        Window.MouseWheel(new(300, 300), new(0, 1), RawInputModifiers.Control);
        Window.MouseWheel(new(300, 300), new(0, 1), RawInputModifiers.Control);

        var last = _fixture.Terminal.Cells!.Value;
        Assert.True(last.Columns < before.Columns);
        var cell = _fixture.Terminal.Font!.Pixels;
        await Task.Run(() =>
        {
            while (shell.NextSize() != (last, cell)) { }
        });
    }

    [AvaloniaFact]
    public async Task Copy_fills_the_clipboard_and_paste_asks_before_several_lines()
    {
        var (shell, emulator) = await _fixture.Open();
        emulator.Selected = "one\ntwo";

        Shortcut(PhysicalKey.C, RawInputModifiers.Shift);
        await Wait.Until(async () => await Window.Clipboard!.TryGetTextAsync() == "one\ntwo");
        Shortcut(PhysicalKey.V, RawInputModifiers.Shift);
        await Wait.Until(() => _fixture.Session.Question is not null);
        Window.UpdateLayout();
        AccessKeys.CheckControls(_fixture.Session.Question!);
        WindowFixture.Click(_fixture.Session.Question!.FindControl<Button>("AcceptButton")!);

        await Wait.Until(() => shell.Input == "one\ntwo");
    }

    [AvaloniaFact]
    public async Task The_scroll_bar_follows_the_frame_and_moves_the_view()
    {
        var (_, emulator) = await _fixture.Open();
        var bar = _fixture.Session.FindControl<ScrollBar>("Scrollback")!;
        Assert.Equal((100, 100), (bar.Maximum, bar.Value));

        bar.Value = 70;

        await Wait.Until(() => emulator.Offset == 30);
        Assert.Equal(
            1,
            emulator.Calls.Count(call => call.StartsWith("scroll", StringComparison.Ordinal))
        );
    }

    [AvaloniaFact]
    public async Task An_ended_session_shows_buttons_with_access_keys()
    {
        var (shell, _) = await _fixture.Open();
        shell.End(new ProgramExit(0));
        var strip = _fixture.Session.FindControl<LiveArea>("StripArea")!;
        await Wait.Until(() => strip.IsOpen);
        Window.UpdateLayout();
        AccessKeys.CheckControls(strip);

        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await Task.Run(_fixture.Ssh.NextConnection);
        await Wait.Until(() => !strip.IsOpen);
    }

    /// <summary>
    /// The text of a host never reaches the left edge, where the marks are: not in a line of its own, and not in a line
    /// that the window wraps.
    /// </summary>
    [AvaloniaFact]
    public async Task No_text_of_a_host_stands_where_a_mark_does()
    {
        _fixture.Ssh.Login = async (questions, cancel) =>
        {
            var jump = questions.ForJump(new("bastion", "me") { KnownHosts = [] });
            jump.ShowBanner(new string('x', 2_000) + "\nFrom the destination:\nmock");
            questions.ShowBanner("last");
            await questions.PasswordAsync(1, cancel);
        };
        _fixture.Controller.Open(new("river", null));
        var session = _fixture.Session;
        var panel = session.FindControl<StackPanel>("BannerTexts")!;
        await Wait.Until(() => panel.Children is [_, _, _, SelectableTextBlock { Text: "last" }]);
        // A tick of the renderer lays nothing out while an earlier picture is still being drawn.
        Window.UpdateLayout();

        var all = panel.GetVisualDescendants().OfType<TextBlock>().ToList();
        var texts = all.OfType<SelectableTextBlock>().ToList();
        var marks = all.Except(texts).ToList();
        Assert.Equal(
            ["From the jump host me@bastion:", "From the destination:"],
            marks.Select(each => each.Text)
        );
        Assert.All(marks, each =>
        {
            Assert.Equal(0, each.TranslatePoint(default, panel)!.Value.X);
            Assert.Equal(FontWeight.Bold, each.FontWeight);
        });
        Assert.All(texts, each => Assert.Equal(BannerView.Indent, each.Bounds.Left));
        // It was wrapped, or this test shows nothing.
        Assert.True(texts[0].TextLayout.TextLines.Count > 3);
        Assert.True(texts[0].Bounds.Bottom <= marks[1].TranslatePoint(default, panel)!.Value.Y);
    }

    [AvaloniaFact]
    public async Task A_banner_shows_above_the_terminal_and_a_question_with_nothing_to_click()
    {
        _fixture.Ssh.Login = async (questions, cancel) =>
        {
            questions.ShowBanner(string.Join('\n', Enumerable.Repeat("Notice", 200)));
            await questions.PasswordAsync(1, cancel);
        };
        _fixture.Controller.Open(new("river", null));
        var session = _fixture.Session;
        var banner = session.FindControl<Border>("BannerPanel")!;
        await Wait.Until(() =>
            session.Question is { Bounds.Height: > 0 } && banner.Bounds.Height > 0
        );
        Window.UpdateLayout();

        Assert.Equal(
            Messages.Get(UiText.AskHostMark),
            session.FindControl<TextBlock>("BannerMark")!.Text
        );
        Assert.True(banner.Bounds.Height < session.Bounds.Height / 2);
        Assert.Equal(
            banner.Bounds.Bottom,
            _fixture.Terminal.TranslatePoint(default, session)!.Value.Y
        );
        Assert.True(
            session.Question!.TranslatePoint(default, session)!.Value.Y >= banner.Bounds.Bottom
        );
        Assert.DoesNotContain(banner.GetVisualDescendants(), each =>
            each is Button and not RepeatButton
        );
        Assert.True(session.Question!.IsKeyboardFocusWithin);

        _fixture.Choose(CommandId.HostBanner);
        Assert.False(session.FindControl<LiveArea>("BannerArea")!.IsOpen);
        _fixture.Choose(CommandId.HostBanner);
        Assert.True(session.FindControl<LiveArea>("BannerArea")!.IsOpen);
    }

    [AvaloniaFact]
    public async Task The_buttons_of_a_new_message_stay_inside_the_window()
    {
        _fixture.Terminals.Writing = _ => throw new InvalidOperationException("broken");
        var login = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Ssh.Login = (_, cancel) => login.Task.WaitAsync(cancel);
        _fixture.Controller.Open(new("river", null));
        var strip = _fixture.Session.FindControl<Border>("Strip")!;
        await Wait.Until(() => Buttons().Any(button => button.Bounds.Width > 0));
        login.SetResult();
        (await (await Task.Run(_fixture.Ssh.NextConnection)).Shell).Send("x");

        await Wait.Until(() =>
            Buttons()
                .Any(button =>
                    button.Content as string == Messages.Get(UiText.ButtonCloseTab)
                    && button.Bounds.Width > 0
                )
        );
        Window.UpdateLayout();
        var button = Assert.Single(Buttons());
        var right = button.TranslatePoint(new(button.Bounds.Width, 0), strip)!.Value.X;
        Assert.True(
            right <= strip.Bounds.Width - strip.Padding.Right,
            $"{right} of {strip.Bounds.Width}"
        );

        IEnumerable<Button> Buttons() =>
            strip.GetVisualDescendants().OfType<Button>().Where(each => each is not RepeatButton);
    }

    [AvaloniaFact]
    public async Task Closing_the_window_asks_while_a_session_is_open()
    {
        await _fixture.Open();
        var closed = false;
        Window.Closed += (_, _) => closed = true;

        Window.Close();
        var dialog = await Dialog<CloseDialog>();
        AccessKeys.CheckControls(dialog);
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Wait.Until(() => Window.OwnedWindows.Count == 0);
        Assert.False(closed);

        Window.Close();
        dialog = await Dialog<CloseDialog>();
        WindowFixture.Click(dialog.FindControl<Button>("CloseButton")!);

        await Wait.Until(() => closed);
    }

    [AvaloniaFact]
    public async Task The_end_of_the_program_waits_for_no_question()
    {
        await _fixture.Open();
        var closed = false;
        Window.Closed += (_, _) => closed = true;
        Window.Close();
        await Dialog<CloseDialog>();

        Window.CloseNow();

        Assert.True(closed);
    }

    [AvaloniaFact]
    public async Task Closing_the_last_tab_shows_the_empty_window_again()
    {
        await _fixture.Open();

        Shortcut(PhysicalKey.W, RawInputModifiers.Shift);

        Assert.Null(Window.SelectedSession);
        Assert.True(Window.FindControl<TextBlock>("EmptyText")!.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_color_scheme_changes_the_selection_too()
    {
        await _fixture.Open();

        _fixture.Choose(CommandId.ColorsNightwater);

        Assert.True(_fixture.Item(CommandId.ColorsNightwater).IsChecked);
        Assert.Equal(
            "nightwater",
            ColorSchemes.All.Single(s => s.Command == CommandId.ColorsNightwater).Id
        );
        await Wait.Until(() => _fixture.Settings.Current.Colors == "nightwater");
    }

    private static SshHostKey FakeKey => App.Tests.Session.FakeSsh.HostKey;

    private void Shortcut(PhysicalKey key, RawInputModifiers held = RawInputModifiers.None) =>
        Window.KeyPressQwerty(key, RawInputModifiers.Control | held);

    private async Task<T> Dialog<T>()
        where T : Window
    {
        await Wait.Until(() => Window.OwnedWindows.OfType<T>().Any());
        return Window.OwnedWindows.OfType<T>().Single();
    }
}
