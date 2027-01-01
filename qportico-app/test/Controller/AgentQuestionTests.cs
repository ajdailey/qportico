using QPortico.App.Command;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>The question about a signature of the user's agent, while the session runs.</summary>
public sealed class AgentQuestionTests : IDisposable
{
    private static readonly SshKeyName _key = new("ssh-ed25519", "SHA256:key");

    private static readonly string _goKeys = Keymap
        .Defaults(OsTraits.Current.HasCommandKey)
        .MenuText(CommandId.GoToQuestion);

    private readonly Services _services = new();
    private readonly FakeMainView _view = new();
    private readonly ManualClock _clock = new();
    private readonly CancellationTokenSource _gone = new();

    private FakeSessionView Tab => _view.Sessions[0];

    public void Dispose()
    {
        _view.CloseNow();
        _gone.Dispose();
        _services.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_answer_counts_and_the_session_goes_on(bool isAllowed)
    {
        await OpenAsync();
        var asking = Ask(new SshUnknownSigning());
        _clock.Advance(AgentUseQuestion.TimeToRead);

        Tab.Answer(isAllowed ? [] : null);

        Assert.Equal(isAllowed, await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
        Assert.Null(Tab.Question);
        Tab.Input.Type("x");
        Assert.Null(Tab.Message);
    }

    /// <summary>The host can open the question under a click that it has asked for.</summary>
    [Fact]
    public async Task A_yes_before_anyone_can_have_read_it_asks_again()
    {
        await OpenAsync();
        var asking = Ask(new SshUnknownSigning());
        _clock.Advance(AgentUseQuestion.TimeToRead - TimeSpan.FromMilliseconds(1));

        Tab.Answer([]);

        Assert.NotNull(Tab.Question);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Tab.Answer([]);
        Assert.NotNull(Tab.Question);
        Assert.False(asking.IsCompleted);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        Tab.Answer([]);
        Assert.True(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
    }

    [Fact]
    public async Task It_waits_behind_the_question_about_a_paste()
    {
        await OpenAsync();
        Tab.Input.Update();
        _view.Clipboard = "one\ntwo";
        _view.Choose(CommandId.Paste);
        _services.Ui.RunUntil(() => Tab.Question is not null);
        var paste = Tab.Question;

        var asking = AskOnly(new SshUnknownSigning());
        _services.Ui.RunUntil(() => _services.Ui.Activity.Trail().Contains("session-question"));

        Assert.Same(paste, Tab.Question);
        Tab.Answer(null);
        Assert.Equal(UiText.ButtonAllowOnce, Tab.Question!.Accept);
        Tab.Answer(null);
        Assert.False(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
    }

    /// <summary>A host must not hold up a paste with its questions. The user's own question goes first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_makes_place_for_a_paste_and_comes_back(bool pastes)
    {
        var shell = await OpenAsync();
        Tab.Input.Update();
        var asking = Ask(new SshUnknownSigning());
        var form = Tab.Question;

        _view.Clipboard = "single";
        _view.Choose(CommandId.Paste);
        Assert.Same(form, Tab.Question);
        _view.Clipboard = "one\ntwo";
        _view.Choose(CommandId.Paste);
        Assert.Equal(UiText.ButtonPaste, Tab.Question!.Accept);
        Assert.False(_view.Enabled[CommandId.GoToQuestion]);
        // The question about a paste does not make place for another one.
        var paste = Tab.Question;
        _view.Choose(CommandId.Paste);
        Assert.Same(paste, Tab.Question);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        Tab.Answer(pastes ? [] : null);

        Assert.Same(form, Tab.Question);
        // The second click of a double click on Paste: the time to read it has started again.
        Tab.Answer([]);
        Assert.Equal(UiText.ButtonAllowOnce, Tab.Question?.Accept);
        Assert.False(asking.IsCompleted);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        Tab.Answer([]);
        Assert.True(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
        Assert.Null(Tab.Question);
        Tab.Input.Type("end");
        await Wait.Until(() => shell.Input.EndsWith("end", StringComparison.Ordinal));
        Assert.Equal(pastes ? "singleone\ntwoend" : "singleend", shell.Input);
    }

    /// <summary>Its two minutes go on behind the question about a paste.</summary>
    [Fact]
    public async Task One_that_ends_behind_a_paste_does_not_come_back()
    {
        await OpenAsync();
        Tab.Input.Update();
        var asking = Ask(new SshUnknownSigning());
        _view.Clipboard = "one\ntwo";
        _view.Choose(CommandId.Paste);
        var paste = Tab.Question;

        await _gone.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        _services.Ui.RunUntil(() => _services.Ui.Activity.Trail().Contains("session-question-end"));

        Assert.Same(paste, Tab.Question);
        Tab.Answer(null);
        Assert.Null(Tab.Question);
    }

    /// <summary>A key that is held or typed just then must not allow anything.</summary>
    [Fact]
    public async Task The_time_to_read_starts_again_when_the_focus_moves_into_it()
    {
        await OpenAsync();
        Assert.False(_view.Enabled[CommandId.GoToQuestion]);
        var asking = Ask(new SshUnknownSigning());
        Assert.True(_view.Enabled[CommandId.GoToQuestion]);
        Assert.Equal(0, Tab.Entered);
        _clock.Advance(AgentUseQuestion.TimeToRead);

        _view.Choose(CommandId.GoToQuestion);

        Assert.Equal(1, Tab.Entered);
        Tab.Answer([]);
        Assert.NotNull(Tab.Question);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        _view.Choose(CommandId.GoToQuestion);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        Tab.Answer([]);
        Assert.True(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
        Assert.False(_view.Enabled[CommandId.GoToQuestion]);
    }

    /// <summary>The host picks the moment, which can be one when the user looks elsewhere.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_time_to_read_counts_only_while_the_user_can_see_it(bool isTab)
    {
        await OpenAsync();
        var asking = Ask(new SshUnknownSigning());
        _clock.Advance(AgentUseQuestion.TimeToRead);
        SetSeen(false);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        // The shortcut cannot start it either.
        _view.Choose(CommandId.GoToQuestion);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        Tab.Answer([]);
        Assert.False(asking.IsCompleted);
        _clock.Advance(AgentUseQuestion.TimeToRead);

        SetSeen(true);
        Tab.Answer([]);

        Assert.False(asking.IsCompleted);
        _clock.Advance(AgentUseQuestion.TimeToRead);
        Tab.Answer([]);
        Assert.True(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));

        void SetSeen(bool isSeen)
        {
            if (isTab)
            {
                _view.Select(isSeen ? Tab : null);
            }
            else
            {
                _view.SetActive(isSeen);
            }
        }
    }

    [Fact]
    public async Task It_says_when_the_request_comes_from_behind_the_host()
    {
        await OpenAsync();
        var asking = Show(
            new SshAgentUse(_key, "", new SshDataSigning("git"))
            {
                Behind = [new("ssh-rsa", "SHA256:\u202eother")],
            }
        );

        var behind = Messages.Format(UiText.AskAgentBehind, "me@river");
        Assert.Equal(
            Messages.Format(UiText.AskAgentDataText, behind, "\"git\"")
                + "\n\n"
                + Messages.Format(UiText.AskAgentBehindText, "me@river", "ssh-rsa", "SHA256:other"),
            Tab.Question!.Text
        );
        // The user has started something there, not on the connected host.
        Assert.Equal(
            Messages.Format(UiText.AskAgentBehindHint, _goKeys, "me@river"),
            Tab.Question.Hint
        );
        Tab.Answer(null);
        Assert.False(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
    }

    /// <summary>Root on the first one can name the others, so the one that asks must not be missing.</summary>
    [Fact]
    public async Task It_names_every_host_behind_in_order()
    {
        await OpenAsync();
        var asking = Show(
            new SshAgentUse(_key, "", new SshUnknownSigning())
            {
                Behind = [new("ssh-rsa", "SHA256:\u202eone"), new("ssh-ed25519", "SHA256:two")],
            }
        );

        Assert.EndsWith(
            "\n\n"
                + Messages.Format(UiText.AskAgentBehindSeveral, "me@river")
                + "\n1. ssh-rsa SHA256:one\n2. ssh-ed25519 SHA256:two",
            Tab.Question!.Text,
            StringComparison.Ordinal
        );
        Tab.Answer(null);
        Assert.False(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
    }

    /// <summary>
    /// The host can put a login in the place of a harmless question while the user looks elsewhere. The two would
    /// differ in one sentence.
    /// </summary>
    [Fact]
    public async Task It_says_first_that_it_is_a_new_question()
    {
        await OpenAsync();
        var use = new SshAgentUse(_key, "", new SshLoginSigning("root", null))
        {
            IsAfterUnanswered = true,
        };
        var asking = Show(use);

        Assert.StartsWith(
            Messages.Get(UiText.AskAgentNew) + "\n\n",
            Tab.Question!.Text,
            StringComparison.Ordinal
        );
        Tab.Answer(null);
        Assert.False(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
        asking = Show(use with { IsAfterUnanswered = false });
        Assert.DoesNotContain(
            Messages.Get(UiText.AskAgentNew),
            Tab.Question!.Text,
            StringComparison.Ordinal
        );
        Tab.Answer(null);
        Assert.False(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
    }

    [Fact]
    public async Task It_names_a_certificate_and_its_users()
    {
        await OpenAsync();
        (string[] Users, string Text)[] cases =
        [
            (
                ["ro\u202eot", "ops"],
                Messages.Format(UiText.AskAgentCertificate, "\"my id\"", "\"root\", \"ops\"")
            ),
            (
                ["1", "2", "3", "4", "5", "6"],
                Messages.Format(
                    UiText.AskAgentCertificate,
                    "\"my id\"",
                    "\"1\", \"2\", \"3\", \"4\", \"5\", ..."
                )
            ),
            ([], Messages.Format(UiText.AskAgentCertificateNobody, "\"my id\"")),
        ];
        foreach (var (users, text) in cases)
        {
            var asking = Show(
                new SshAgentUse(_key, "", new SshUnknownSigning())
                {
                    Certificate = new SshAgentCertificate("my\u202e id", users),
                }
            );

            Assert.Equal($"ssh-ed25519 SHA256:key\n{text}", Tab.Question!.Quote);
            Tab.Answer(null);
            Assert.False(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
        }
    }

    [Fact]
    public async Task A_pause_shows_with_a_button_until_it_ends()
    {
        await OpenAsync();
        using var ended = new CancellationTokenSource();
        var resumed = 0;
        _services.Ssh.Questions.WarnAgentPaused(
            new SshAgentPause(TimeSpan.FromMinutes(5), () => resumed++, ended.Token)
        );
        _services.Ui.RunUntil(() => Tab.Message is not null);

        Assert.Equal(Messages.Format(UiText.SessionAgentPaused, 5), Tab.Message!.Text);
        Assert.Equal(MessageAction.AllowQuestions, Assert.Single(Tab.Message.Actions));
        Tab.Input.Choose(MessageAction.AllowQuestions);
        Assert.Equal(1, resumed);
        await ended.CancelAsync();
        _services.Ui.RunUntil(() => Tab.Message is null);
    }

    [Fact]
    public async Task The_end_of_an_older_pause_does_not_take_the_message_away()
    {
        await OpenAsync();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var questions = _services.Ssh.Questions;
        questions.WarnAgentPaused(new(TimeSpan.FromMinutes(5), () => { }, first.Token));
        questions.WarnAgentPaused(new(TimeSpan.FromMinutes(6), () => { }, second.Token));

        await first.CancelAsync();
        _services.Ui.RunUntil(() =>
            _services.Ui.Activity.Trail().Contains("session-agent-pause-end")
        );

        Assert.Equal(Messages.Format(UiText.SessionAgentPaused, 6), Tab.Message!.Text);
    }

    [Fact]
    public async Task It_goes_when_the_host_asks_no_more()
    {
        await OpenAsync();
        var asking = Ask(new SshUnknownSigning());

        await _gone.CancelAsync();
        _services.Ui.RunUntil(() => Tab.Question is null);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
    }

    [Fact]
    public async Task It_names_the_host_the_key_and_what_the_signature_is_good_for()
    {
        await OpenAsync();
        (SshSigningPurpose Purpose, string Text)[] cases =
        [
            (
                new SshLoginSigning("ro\u202eot\"", new("ssh-rsa", "SHA256:host")),
                Messages.Format(
                    UiText.AskAgentLoginText,
                    "me@river",
                    "\"root\\\"\"",
                    "ssh-rsa",
                    "SHA256:host"
                )
            ),
            (
                new SshLoginSigning("root", null),
                Messages.Format(UiText.AskAgentLoginAnywhereText, "me@river", "\"root\"")
            ),
            (
                new SshLoginSigning("root", null) { ClaimedKey = new("ssh-rsa", "SHA256:\u202eh") },
                Messages.Format(
                    UiText.AskAgentLoginClaimedText,
                    "me@river",
                    "\"root\"",
                    "ssh-rsa",
                    "SHA256:h"
                )
            ),
            (
                new SshDataSigning("git"),
                Messages.Format(UiText.AskAgentDataText, "me@river", "\"git\"")
            ),
            (new SshUnknownSigning(), Messages.Format(UiText.AskAgentUnknownText, "me@river")),
        ];
        foreach (var (purpose, text) in cases)
        {
            var asking = Ask(purpose);

            var form = Tab.Question!;
            Assert.Equal(text, form.Text);
            Assert.Equal(Messages.Format(UiText.AskAgentTitle, "me@river"), form.Title);
            Assert.Equal("\"my key\"\nssh-ed25519 SHA256:key", form.Quote);
            Assert.Equal(QuestionDefault.Decline, form.Default);
            Assert.True(form.ComesUnasked);
            Assert.Contains(_goKeys, form.Hint, StringComparison.Ordinal);
            // An access key would answer although the terminal has the focus.
            Assert.All((UiText[])[form.Accept, form.Decline], button =>
                Assert.Null(Mnemonics.Key(Messages.Get(button)))
            );
            Tab.Answer(null);
            Assert.False(await asking.WaitAsync(TestSettings.Bound, CancellationToken.None));
        }
    }

    private async Task<FakeShell> OpenAsync()
    {
        new MainController(_view, _services.App, _clock).Open(Destination.Parse("me@river")!);
        var shell = await _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => _view.Protection.Text is not null);
        return shell;
    }

    /// <summary>The comment is the agent's, which can hold anything.</summary>
    private Task<bool> AskOnly(SshSigningPurpose purpose) =>
        AskOnly(new SshAgentUse(_key, "my\u202e key", purpose));

    private Task<bool> AskOnly(SshAgentUse use) =>
        _services.Ssh.Questions.AllowAgentUseAsync(use, _gone.Token).AsTask();

    private Task<bool> Ask(SshSigningPurpose purpose) =>
        Show(new SshAgentUse(_key, "my\u202e key", purpose));

    private Task<bool> Show(SshAgentUse use)
    {
        var asking = AskOnly(use);
        _services.Ui.RunUntil(() => Tab.Question is not null);
        return asking;
    }
}
