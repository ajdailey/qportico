using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Controller;

/// <summary>The sessions of a window, over a scripted host and emulator.</summary>
public sealed class SessionsControllerTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeMainView _view = new();
    private readonly MainController _controller;

    public SessionsControllerTests() => _controller = new MainController(_view, _services.App);

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    private FakeSessionView Tab => _view.Sessions[^1];

    private int Platform => _services.App.Os.TerminalFontPoints;

    /// <summary>The font can be installed later, so the setting stays.</summary>
    [Fact]
    public async Task A_font_that_is_not_fixed_width_is_refused_with_a_notice()
    {
        using var services = new Services();
        await services.App.Settings.UpdateAsync(settings =>
            settings with
            {
                Font = new("Mock Serif", 20),
            }
        );
        var view = new FakeMainView { BadFont = "Mock Serif" };
        var controller = new MainController(view, services.App);

        controller.Open(new Destination("river", null, 22));

        Assert.Equal(
            (null, 20),
            (view.Sessions[0].Look.FontFamily, view.Sessions[0].Look.FontPoints)
        );
        Assert.Equal(Messages.Format(UiText.NoticeFontRefused, "Mock Serif"), view.Notice);
        Assert.Equal("Mock Serif", services.App.Settings.Current.Font.Family);
        Assert.Contains(
            "Mock Serif",
            Assert.Single(services.App.Recent.Snapshot()),
            StringComparison.Ordinal
        );
        view.CloseNow();
    }

    [Fact]
    public async Task Connect_opens_a_tab_that_shows_the_protection()
    {
        _view.Choose(CommandId.Connect);
        Assert.Equal(new ConnectForm("", "", ""), _view.Connect);
        Assert.Null(_view.Submit!(new ConnectForm("river", "me", "2222")));
        Assert.Equal("Connecting to me@river:2222...", Tab.Message!.Text);

        await Connected();

        Assert.Equal("me@river:2222", Tab.Title);
        Assert.Equal("me@river:2222 - QPortico", _view.Title);
        Assert.Null(Tab.Message);
        Assert.Equal(($"Post-quantum protection: {FakeSsh.Hybrid}", false), _view.Protection);
        Assert.Equal(2222, _services.Ssh.Target!.Port);
    }

    [Fact]
    public async Task A_connection_gets_the_tunnel_limits_of_the_settings()
    {
        await _services.App.Settings.UpdateAsync(settings =>
            settings with
            {
                Tunnel = new TunnelSettings(12, 34),
            }
        );
        _controller.Open(new Destination("river", null, 22));

        await Connected();

        Assert.Equal(
            new SshTunnelLimits { Connections = 12, Request = TimeSpan.FromSeconds(34) },
            _services.Ssh.Target!.Tunnels
        );
    }

    [Theory]
    [InlineData("", "me", "22", UiText.ConnectBadHost)]
    [InlineData("a b", "me", "22", UiText.ConnectBadHost)]
    [InlineData("river", "m\u0001e", "22", UiText.ConnectBadUser)]
    [InlineData("river", "me", "x", UiText.ConnectBadPort)]
    public void A_field_that_is_wrong_keeps_the_dialog(
        string host,
        string user,
        string port,
        UiText error
    )
    {
        _view.Choose(CommandId.Connect);

        Assert.Equal(Messages.Get(error), _view.Submit!(new ConnectForm(host, user, port)));
        Assert.Empty(_view.Sessions);
    }

    [Fact]
    public void The_host_field_takes_a_whole_destination_and_an_empty_user_is_the_local_one()
    {
        _view.Choose(CommandId.Connect);

        Assert.Null(_view.Submit!(new ConnectForm("you@river:23", "me", "22")));
        Assert.Equal("you@river:23", Tab.Destination);
        Assert.Null(_view.Submit!(new ConnectForm("river:22", "me", "2222")));
        _services.Ui.RunUntil(() => Tab.Title == "me@river");
        Assert.Null(_view.Submit!(new ConnectForm("river", "", "")));
        Assert.Equal("river", Tab.Destination);
        _services.Ui.RunUntil(() => Tab.Destination == "me@river");
    }

    [Fact]
    public async Task A_classical_key_exchange_warns_until_dismissed()
    {
        _services.Ssh.KeyExchange = "curve25519-sha256";
        await Open();

        Assert.Equal(MessageSeverity.Warning, Tab.Message!.Severity);
        Assert.Contains("curve25519-sha256", Tab.Message.Text, StringComparison.Ordinal);
        Assert.True(_view.Protection.Warning);
        Assert.True(_view.Enabled[CommandId.DismissMessage]);

        _view.Choose(CommandId.DismissMessage);

        Assert.Null(Tab.Message);
        Assert.False(_view.Enabled[CommandId.DismissMessage]);
    }

    [Fact]
    public async Task Reset_Terminal_works_while_the_session_is_connected()
    {
        _controller.Open(Destination.Parse("river")!);
        Assert.False(_view.Enabled[CommandId.ResetTerminal]);
        _services.Ui.RunUntil(() => _view.Enabled[CommandId.ResetTerminal]);

        _view.Choose(CommandId.ResetTerminal);

#pragma warning disable CA2000 // The session disposes it.
        var calls = _services.Terminals.Next().Calls;
#pragma warning restore CA2000
        await Wait.Until(() => calls.Contains("reset, keeps text True"));
    }

    [Fact]
    public async Task Banners_are_cleaned_kept_after_the_login_and_hidden_by_command()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions.ShowBanner("Notice\u001b[2J\r\nsecond \u202eline\n");
            questions.ShowBanner(" \u0007\n");
            questions.ShowBanner("More");
            return Task.CompletedTask;
        };
        await Open();

        const string Expected = "Notice[2J\nsecond line\n\nMore";
        Assert.Equal(Expected, Tab.Banner);
        Assert.DoesNotContain("Notice", Tab.Screen, StringComparison.Ordinal);
        Assert.True(_view.Enabled[CommandId.HostBanner]);
        Assert.True(_view.Marks[CommandId.HostBanner]);

        _view.Choose(CommandId.HostBanner);
        Assert.Null(Tab.Banner);
        Assert.False(_view.Marks[CommandId.HostBanner]);

        _view.Choose(CommandId.HostBanner);
        Assert.Equal(Expected, Tab.Banner);
    }

    [Fact]
    public void A_new_attempt_drops_the_banner_of_the_last()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions.ShowBanner("Notice");
            throw new SshException(SshFailure.Other, "no");
        };
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => _view.Enabled[CommandId.ConnectAgain]);
        Assert.Equal("Notice", Tab.Banner);

        _services.Ssh.Login = (_, _) => Task.CompletedTask;
        _view.Choose(CommandId.ConnectAgain);
        _services.Ui.RunUntil(() => Tab.Message is null);

        Assert.Null(Tab.Banner);
        Assert.False(_view.Enabled[CommandId.HostBanner]);
    }

    [Fact]
    public void Many_banners_are_cut_and_wait_as_one_post()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            for (var i = 0; i < 1000; i++)
            {
                questions.ShowBanner(new string('x', 100));
            }
            return Task.CompletedTask;
        };
        _controller.Open(Destination.Parse("river")!);
        _services.Ssh.NextConnection();
        _services.Ui.RunUntil(() => Tab.Banner?.Length >= HostTextLength.Banner);

        Assert.InRange(Tab.Banner!.Length, HostTextLength.Banner, HostTextLength.Banner + 5);
    }

    [Theory]
    [InlineData(SshTrust.No)]
    [InlineData(SshTrust.Once)]
    [InlineData(SshTrust.Always)]
    public void An_unknown_host_key_is_shown_and_declining_is_the_default(SshTrust answer)
    {
        SshTrust? trusted = null;
        _services.Ssh.Login = async (questions, cancel) =>
            trusted = await questions.TrustHostAsync(FakeSsh.HostKey, hasAuthority: false, cancel);
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);

        var form = Tab.Question!;
        Assert.Equal(QuestionDefault.Decline, form.Default);
        Assert.Equal("SHA256:abc", form.Quote);
        Assert.Contains("ssh-ed25519", form.Text, StringComparison.Ordinal);
        Choose(form, answer);

        _services.Ui.RunUntil(() => trusted == answer);
    }

    [Theory]
    [InlineData(SshTrust.No, true)]
    [InlineData(SshTrust.Once, true)]
    [InlineData(SshTrust.Always, true)]
    [InlineData(SshTrust.No, false)]
    public void An_unexpected_host_key_is_a_warning_without_a_default(SshTrust answer, bool known)
    {
        SshTrust? trusted = null;
        var warning = new SshHostKeyWarning(
            FakeSsh.HostKey,
            known ? [new SshHostKey("river", 22, "ssh-\u202ersa", "SHA256:old")] : [],
            known ? null : SshCertificateProblem.Missing
        );
        _services.Ssh.Login = async (questions, cancel) =>
            trusted = await questions.TrustOtherKeyAsync(warning, cancel);
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);

        var form = Tab.Question!;
        Assert.Equal(QuestionDefault.None, form.Default);
        Assert.Equal(Messages.Get(UiText.AskOtherKeyTitle), form.Title);
        Assert.Contains("ssh-ed25519 SHA256:abc", form.Quote, StringComparison.Ordinal);
        Assert.Equal(known, form.Quote!.Contains("\nssh-rsa SHA256:old", StringComparison.Ordinal));
        Assert.Contains(known ? "the key you know" : "certificate authority", form.Text);
        Choose(form, answer);

        _services.Ui.RunUntil(() => trusted == answer);
    }

    private void Choose(QuestionForm form, SshTrust answer)
    {
        Assert.Equal(UiText.ButtonConnectOnce, form.Alternative);
        if (answer == SshTrust.Once)
        {
            Tab.ChooseAlternative();
        }
        else
        {
            Tab.Answer(answer == SshTrust.Always ? [] : null);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_copy_that_fails_gives_a_notice(bool fails)
    {
        await Open();
#pragma warning disable CA2000 // The session disposes the emulator.
        _services.Terminals.Next().Selected = "text";
#pragma warning restore CA2000
        _view.CannotCopy = fails;

        _view.Choose(CommandId.Copy);
        _services.Ui.RunUntil(() => _view.Copied == "text" || _view.Notice is not null);

        Assert.Equal(fails ? Messages.Get(UiText.NoticeNotCopied) : null, _view.Notice);
    }

    [Fact]
    public void Text_of_the_host_is_cleaned_marked_and_has_no_access_key()
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions.AnswerAsync(
                new SshInteractiveRequest(
                    "",
                    "Type\u202e your \u001bcode",
                    [new SshInteractiveQuestion("one_time_code:", Secret: false)]
                ),
                cancel
            );
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);

        var form = Tab.Question!;
        Assert.Equal("Type your code", form.Quote);
        Assert.Equal(Messages.Get(UiText.AskHostMark), form.QuoteLabel);
        Assert.Equal("one_time_code:", Mnemonics.Plain(form.Fields[0].Label));
        Assert.Null(Mnemonics.Key(form.Fields[0].Label));
    }

    [Fact]
    public async Task A_new_password_is_taken_only_when_both_fields_have_it()
    {
        SecretText? given = null;
        _services.Ssh.Login = async (questions, cancel) =>
            given = await questions.NewPasswordAsync("Too old\u202e", 1, cancel);
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);
        var form = Tab.Question!;
        Assert.Equal("Too old", form.Quote);
        Assert.Equal([true, true], form.Fields.Select(field => field.Secret));

        Tab.Answer("one", "two");

        Assert.Null(given);
        Assert.Equal(Messages.Get(UiText.AskNewPasswordDiffers), Tab.Question!.Text);
        Tab.Answer("new", "new");
        await _services.Ssh.NextConnection().Shell;

        Assert.Equal("new", given!.Span);
        given.Dispose();
    }

    [Fact]
    public void Declining_a_password_ends_the_attempt()
    {
        _services.Ssh.Login = async (questions, cancel) => await questions.PasswordAsync(1, cancel);
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Tab.Answer(null);

        _services.Ui.RunUntil(() => _view.Enabled[CommandId.ConnectAgain]);
        Assert.Equal(Messages.Get(UiText.SessionCanceled), Tab.Message!.Text);
    }

    [Fact]
    public void Declining_a_passphrase_goes_on_without_the_key()
    {
        object? passphrase = "none";
        _services.Ssh.Login = async (questions, cancel) =>
            passphrase = await questions.PassphraseAsync("id_rsa", [], 1, cancel);
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Tab.Answer(null);
        _services.Ssh.NextConnection();

        Assert.Null(passphrase);
    }

    [Fact]
    public async Task An_ended_session_connects_again()
    {
        var shell = await Open();
        shell.End(new ProgramExit(0, "KILL"));
        _services.Ui.RunUntil(() => _view.Enabled[CommandId.ConnectAgain]);
        Assert.Contains("signal KILL", Tab.Message!.Text, StringComparison.Ordinal);
        Assert.Null(_view.Protection.Text);

        _view.Choose(CommandId.ConnectAgain);

        await Connected();
        Assert.False(_view.Enabled[CommandId.ConnectAgain]);
    }

    [Fact]
    public async Task The_title_of_the_program_is_cleaned_and_a_hidden_tab_marks_its_bell()
    {
        var first = await Open();
        var firstTab = Tab;
        await Open();

        first.Send("title:vi\u202em;bell;");
        _services.Ui.RunUntil(() => firstTab.Attention);

        Assert.Equal("vim", firstTab.Title);
        Assert.Equal("me@river", firstTab.Destination);
        Assert.Equal("me@river - QPortico", _view.Title);

        _view.Choose(CommandId.NextTab);

        Assert.False(firstTab.Attention);
        Assert.Equal("vim - QPortico", _view.Title);
    }

    [Fact]
    public async Task A_hidden_tab_shows_its_last_frame_once_it_is_selected()
    {
        var first = await Open();
        var firstTab = Tab;
        await Open();
        first.Send("title:seen;news");
        _services.Ui.RunUntil(() => firstTab.Title == "seen");
        Assert.DoesNotContain("news", firstTab.Screen, StringComparison.Ordinal);

        _view.Select(firstTab);

        _services.Ui.RunUntil(() => firstTab.Screen.Contains("news", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("one", false, false, 1)]
    [InlineData("one\ntwo", true, false, 2)]
    [InlineData("one\ntwo", false, true, 2)]
    [InlineData("rm -r x\r", false, true, 1)]
    [InlineData("one\r\ntwo\r\n", false, true, 2)]
    public async Task Several_lines_are_confirmed_unless_the_program_knows_a_paste(
        string text,
        bool bracketed,
        bool asks,
        int lines
    )
    {
        var shell = await Open();
#pragma warning disable CA2000 // The session disposes the emulator.
        var emulator = _services.Terminals.Next();
#pragma warning restore CA2000
        emulator.Modes = bracketed ? TerminalModes.BracketedPaste : TerminalModes.None;
        shell.Send("prompt");
        _services.Ui.RunUntil(() => Tab.Screen.Contains("prompt", StringComparison.Ordinal));
        _view.Clipboard = text;

        _view.Choose(CommandId.Paste);

        Assert.Equal(asks, Tab.Question is not null);
        if (asks)
        {
            Assert.Equal(QuestionDefault.Decline, Tab.Question!.Default);
            Assert.EndsWith($"Lines: {lines}.", Tab.Question.Text, StringComparison.Ordinal);
            Tab.Answer(null);
            _view.Choose(CommandId.Paste);
            Tab.Answer([]);
        }
        Tab.Input.Type("end");
        await Wait.Until(() => shell.Input.EndsWith("end", StringComparison.Ordinal));
        Assert.Equal(text + "end", shell.Input);
    }

    [Fact]
    public async Task Closing_a_tab_ends_its_session_only()
    {
        var first = await Open();
        var second = await Open();

        _view.Choose(CommandId.CloseTab);

        await second.Disposed.Task.WaitAsync(
            TestSettings.Bound,
            TestContext.Current.CancellationToken
        );
        Assert.Single(_view.Sessions);
        Assert.False(first.Disposed.Task.IsCompleted);
        Assert.False(_view.Enabled[CommandId.NextTab]);
    }

    [Fact]
    public async Task Closing_the_window_asks_while_a_session_is_open()
    {
        var shell = await Open();

        _view.RequestClose();
        _view.Choose(CommandId.Exit);
        Assert.Contains("1", _view.CloseQuestion, StringComparison.Ordinal);
        _view.CloseAnswer!(false);
        Assert.False(_view.IsClosed);

        _view.RequestClose();
        _view.CloseAnswer!(true);
        Assert.True(_view.IsClosed);
        await shell.Disposed.Task.WaitAsync(
            TestSettings.Bound,
            TestContext.Current.CancellationToken
        );
    }

    [Fact]
    public async Task Closing_the_window_does_not_ask_for_sessions_that_ended()
    {
        var shell = await Open();
        shell.End(null);
        _services.Ui.RunUntil(() => _view.Enabled[CommandId.ConnectAgain]);

        _view.RequestClose();

        Assert.Null(_view.CloseQuestion);
        Assert.True(_view.IsClosed);
    }

    [Fact]
    public async Task Zoom_changes_every_tab_and_is_saved()
    {
        await Open();
        await Open();

        _view.Choose(CommandId.ZoomIn);
        Tab.Input.Zoom(2);

        Assert.All(_view.Sessions, tab => Assert.Equal(Platform + 3, tab.Look.FontPoints));
        Assert.Equal($"Font size {Platform + 3} pt", _view.Notice);
        await _services.App.Workers.CloseAsync(TestSettings.Bound);
        Assert.Equal(new FontSettings(Zoom: Platform + 3), Reload().Font);
    }

    [Fact]
    public async Task Zoom_stops_at_the_limits_and_reset_returns_to_the_set_size()
    {
        await _services.App.Settings.UpdateAsync(settings =>
            settings with
            {
                Font = new(null, Size: 20),
            }
        );
        var view = new FakeMainView();
        var controller = new MainController(view, _services.App);
        controller.Open(Destination.Parse("river")!);
        await Connected();
        var tab = Assert.Single(view.Sessions);

        tab.Input.Zoom(-100);
        Assert.Equal(FontSettings.Smallest, tab.Look.FontPoints);
        tab.Input.Zoom(1000);
        Assert.Equal(FontSettings.Largest, tab.Look.FontPoints);
        view.Choose(CommandId.ZoomReset);
        Assert.Equal(20, tab.Look.FontPoints);
        view.CloseNow();
    }

    [Fact]
    public async Task A_color_scheme_reaches_the_terminal_and_is_saved()
    {
        await Open();
#pragma warning disable CA2000 // The session disposes the emulator.
        var emulator = _services.Terminals.Next();
#pragma warning restore CA2000

        _view.SetDark(true);
        Assert.Equal(ColorSchemes.Find("dark", false).Terminal.Background, Tab.Look.Background);
        _view.Choose(CommandId.ColorsNightwater);
        _view.SetDark(false);
        Tab.Input.Type("end");
        await Wait.Until(() => emulator.Calls.Contains("type end"));

        var chosen = ColorSchemes.Find("nightwater", false);
        Assert.Same(chosen.Terminal, emulator.Colors);
        Assert.Equal(chosen.Selection, Tab.Look.Selection);
        Assert.Equal(2, emulator.Calls.Count(call => call == "colors"));
        Assert.True(_view.Marks[CommandId.ColorsNightwater]);
        Assert.False(_view.Marks[CommandId.ColorsFollowTheme]);
        await _services.App.Workers.CloseAsync(TestSettings.Bound);
        Assert.Equal("nightwater", Reload().Colors);
    }

    private async Task<FakeShell> Open()
    {
        _controller.Open(Destination.Parse("river")!);
        return await Connected();
    }

    /// <summary>Waits until the newest attempt has a shell and its tab shows it.</summary>
    private async Task<FakeShell> Connected()
    {
        var shell = await _services.Ssh.NextConnection().Shell;
        if (_view.Sessions.Count > 0)
        {
            _services.Ui.RunUntil(() => _view.Protection.Text is not null);
        }
        return shell;
    }

    private Settings Reload() =>
        new SettingsStore(
            _services.Settings,
            _services.App.Os,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance
        ).Load();
}
