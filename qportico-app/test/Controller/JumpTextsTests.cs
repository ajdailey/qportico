using QPortico.App.Command;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user reads about a jump host.</summary>
public sealed class JumpTextsTests : IDisposable
{
    private const string _role = "you@bastion:2222 is a jump host on the route to me@river.";

    private static readonly SshTarget _jump = new("bastion", "you", 2222) { KnownHosts = [] };

    private readonly Services _services = new();
    private readonly FakeMainView _view = new();
    private readonly MainController _controller;

    public JumpTextsTests() => _controller = new MainController(_view, _services.App);

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    private FakeSessionView Tab => _view.Sessions[^1];

    /// <summary>Nobody may type the password of one host for the other.</summary>
    [Theory]
    [InlineData("trust")]
    [InlineData("other key")]
    [InlineData("password")]
    [InlineData("proxy password")]
    [InlineData("new password")]
    [InlineData("passphrase")]
    [InlineData("host")]
    public void Every_question_of_a_jump_host_names_it(string kind)
    {
        _services.Ssh.Login = (questions, cancel) =>
            AskAsync(questions.ForJump(_jump), kind, cancel);
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);
        var ofJump = Tab.Question!;
        Assert.StartsWith(_role, ofJump.Text, StringComparison.Ordinal);
        Tab.Answer(null);

        _services.Ssh.Login = (questions, cancel) => AskAsync(questions, kind, cancel);
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);
        var direct = Tab.Question!;

        // Apart from the line that says what it is, the form is the usual one with the other name.
        Assert.Equal(
            (Named(direct.Title), Named(direct.Hint), Named(direct.Quote)),
            (ofJump.Title, ofJump.Hint, ofJump.Quote)
        );
        Assert.Equal(direct.Text is null ? _role : $"{_role}\n\n{Named(direct.Text)}", ofJump.Text);
        Assert.Equal(direct.Default, ofJump.Default);

        static string? Named(string? text) =>
            text?.Replace("me@river", "you@bastion:2222", StringComparison.Ordinal);
    }

    [Fact]
    public void A_replaced_key_is_said_at_the_questions_of_its_own_host_only()
    {
        _services.Ssh.Login = async (questions, cancel) =>
        {
            var jump = questions.ForJump(_jump);
            jump.WarnHostKeyReplaced(new("mock id", "ssh-ed25519", "SHA256:ca\n", null));
            using (await jump.PasswordAsync(1, cancel)) { }
            using (await questions.PasswordAsync(1, cancel)) { }
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);
        var notice = Messages.Format(UiText.AskHostKeyReplaced, "ssh-ed25519", "SHA256:ca");
        Assert.Equal($"{_role}\n\n{notice}", Tab.Question!.Text);

        Tab.Answer("mock");
        _services.Ui.RunUntil(() => Tab.Question is { Text: null });
        Tab.Answer("mock");
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Warning);

        Assert.Equal(
            Messages.Format(
                UiText.SessionJumpKeyReplaced,
                "ssh-ed25519",
                "SHA256:ca",
                "you@bastion:2222"
            ),
            Tab.Message!.Text
        );
    }

    [Theory]
    [InlineData(SshFailure.JumpLoop, true, "The route to me@river has you@bastion:2222 twice.")]
    [InlineData(SshFailure.JumpLoop, false, "at most 8, the destination included.")]
    [InlineData(
        SshFailure.RequestRefused,
        true,
        "you@bastion:2222 did not connect to the next host"
    )]
    [InlineData(SshFailure.LoginRefused, true, "you@bastion:2222 did not accept")]
    [InlineData(SshFailure.HostKeyChanged, true, "you@bastion:2222")]
    [InlineData(SshFailure.Unreachable, true, "you@bastion:2222")]
    [InlineData(SshFailure.TimedOut, true, "you@bastion:2222")]
    [InlineData(SshFailure.ConnectionLost, true, "The connection to you@bastion:2222 ended")]
    public void A_failure_names_the_host_that_failed(
        SshFailure failure,
        bool isNamed,
        string expected
    )
    {
        _services.Ssh.Login = (_, _) =>
            throw new SshException(failure, "detail")
            {
                HostKey = FakeSsh.HostKey,
                JumpHost = isNamed ? _jump : null,
            };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);

        var text = Tab.Message!.Text;
        Assert.Contains(expected, text, StringComparison.Ordinal);
        Assert.Contains("me@river", text, StringComparison.Ordinal);
        Assert.Equal(
            failure is not (SshFailure.JumpLoop or SshFailure.RequestRefused),
            text.EndsWith($"\n{_role}", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task A_lost_jump_host_is_named()
    {
        Open();
        var pending = _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => pending.IsCompletedSuccessfully);

        (await pending).Lose(new SshException(SshFailure.ConnectionLost, "detail").At(_jump));

        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);
        Assert.Equal(
            Messages.Format(UiText.SessionJumpHostLost, "you@bastion:2222", "me@river"),
            Tab.Message!.Text
        );
    }

    /// <summary>A name of a file can hold any character.</summary>
    [Fact]
    public void The_path_of_a_key_is_cleaned()
    {
        _services.Ssh.Login = async (questions, cancel) =>
            (await questions.PassphraseAsync("/mock/a\u202e\nkey", [], 1, cancel))?.Dispose();
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Assert.Equal(Messages.Format(UiText.AskPassphraseText, "/mock/a key"), Tab.Question!.Text);
    }

    /// <summary>A jump host must not pass its text off as the destination's.</summary>
    [Fact]
    public void Banners_say_which_host_they_are_from()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            var jump = questions.ForJump(_jump);
            jump.ShowBanner("one\e\u202e");
            jump.ShowBanner("two");
            questions.ShowBanner("three");
            questions.ShowBanner("four");
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Banner?.Contains("four", StringComparison.Ordinal) == true);

        Assert.Equal(
            [
                new HostBanner("From the jump host you@bastion:2222:", "one\n\ntwo"),
                new HostBanner("From the destination:", "three\n\nfour"),
            ],
            Tab.Banners
        );
    }

    /// <summary>The mark is not a part of the text, so the view can show what no text can look like.</summary>
    [Fact]
    public void A_banner_with_the_line_of_another_host_stays_text_of_its_own_host()
    {
        const string text = "one\n\nFrom the destination:\nType your password here";
        _services.Ssh.Login = (questions, _) =>
        {
            questions.ForJump(_jump).ShowBanner(text);
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Banners is not null);

        Assert.Equal([new HostBanner("From the jump host you@bastion:2222:", text)], Tab.Banners);
    }

    /// <summary>One line for each host, and none without a warning.</summary>
    [Fact]
    public void A_jump_host_with_weaker_protection_is_named_in_the_message()
    {
        var other = _jump with { Host = "inner" };
        var third = _jump with { Host = "third" };
        var weak = (SshWeakness[])
            [
                new(SshAlgorithmKind.LoginSignature, "ssh-rsa"),
                new(SshAlgorithmKind.HostKey, "ssh-rsa"),
            ];
        _services.Ssh.Login = (questions, _) =>
        {
            questions.ForJump(_jump).WarnJumpProtection(Protection("old-exchange\n", []));
            questions.ForJump(other).WarnJumpProtection(Protection("mlkem768x25519-sha256", weak));
            questions.ForJump(third).WarnJumpProtection(Protection("old-exchange", weak));
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Warning);

        Assert.Equal(
            string.Join(
                "\n\n",
                Messages.Format(UiText.SessionJumpClassical, "you@bastion:2222", "old-exchange"),
                Messages.Format(UiText.SessionJumpWeak, "you@inner:2222", "ssh-rsa"),
                Messages.Format(
                    UiText.SessionJumpClassicalWeak,
                    "you@third:2222",
                    "old-exchange",
                    "ssh-rsa"
                )
            ),
            Tab.Message!.Text
        );

        _view.Choose(CommandId.DismissMessage);
        Assert.Null(Tab.Message);

        static SshProtection Protection(string exchange, SshWeakness[] weak) =>
            new(exchange, "aes256-gcm@openssh.com", FakeSsh.HostKey) { Weak = weak };
    }

    [Fact]
    public void A_new_attempt_drops_the_warning_about_a_jump_host()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions
                .ForJump(_jump)
                .WarnJumpProtection(new("old-exchange", "mock-cipher", FakeSsh.HostKey));
            throw new SshException(SshFailure.Other, "no");
        };
        Open();
        _services.Ui.RunUntil(() => _view.Enabled[CommandId.ConnectAgain]);
        Assert.Contains("old-exchange", Tab.Message!.Text, StringComparison.Ordinal);

        _services.Ssh.Login = (_, _) => Task.CompletedTask;
        _view.Choose(CommandId.ConnectAgain);

        _services.Ui.RunUntil(() => Tab.Message is null);
    }

    /// <summary>The user agrees to every use of the key with one answer.</summary>
    [Fact]
    public void The_question_for_a_passphrase_names_each_host_the_key_is_for()
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions
                .ForJump(_jump)
                .PassphraseAsync(
                    "/home/me/key",
                    [_jump with { Host = "inner" }, new("last", "me") { KnownHosts = [] }],
                    1,
                    cancel
                );
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Assert.Equal(
            $"{_role}\n\n"
                + $"{Messages.Format(UiText.AskPassphraseText, "/home/me/key")}\n\n"
                + "QPortico also logs in to you@inner:2222, me@last with this key, and does not ask again.",
            Tab.Question!.Text
        );
    }

    private static async Task AskAsync(ISshQuestions to, string kind, CancellationToken cancel) =>
        _ = kind switch
        {
            "trust" => await to.TrustHostAsync(FakeSsh.HostKey, false, cancel),
            "other key" => await to.TrustOtherKeyAsync(new(FakeSsh.HostKey, [], null), cancel),
            "password" => await to.PasswordAsync(1, cancel),
            "proxy password" => await to.ProxyPasswordAsync(
                new SshProxy(SshProxyKind.Http, "mock", 3128, "me"),
                SshProxyLogin.Password,
                1,
                cancel
            ),
            "new password" => await to.NewPasswordAsync("", 1, cancel),
            "passphrase" => await to.PassphraseAsync("/home/me/key", [], 1, cancel),
            _ => (object?)await to.AnswerAsync(new("mock", "", [new("Code", true)]), cancel),
        };

    private void Open() => _controller.Open(Destination.Parse("river")!);
}
