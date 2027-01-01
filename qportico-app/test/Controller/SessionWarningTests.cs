using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user reads about key files, damaged known keys and the questions of a host.</summary>
public sealed class SessionWarningTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeMainView _view = new();
    private readonly MainController _controller;

    public SessionWarningTests() => _controller = new MainController(_view, _services.App);

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    private FakeSessionView Tab => _view.Sessions[^1];

    [Theory]
    [InlineData(FakeSsh.Hybrid, false)]
    [InlineData("curve25519-sha256", true)]
    public void A_key_file_others_can_read_is_named_once_connected(string exchange, bool classical)
    {
        _services.Ssh.KeyExchange = exchange;
        _services.Ssh.Login = (questions, _) =>
        {
            questions.WarnReadableKeyFile("/home/me/one\u202e\nforged");
            questions.WarnReadableKeyFile("/home/me/two");
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Warning);

        var text = Tab.Message!.Text;
        Assert.EndsWith(
            Messages.Format(UiText.SessionReadableKeyFile, "/home/me/one forged\n/home/me/two"),
            text,
            StringComparison.Ordinal
        );
        Assert.Equal(classical, text.Contains("quantum", StringComparison.Ordinal));
        Assert.Equal([MessageAction.Dismiss], Tab.Message.Actions);
    }

    /// <summary>A new attempt starts without the files of the last one.</summary>
    [Fact]
    public void A_failed_login_names_the_file_too_and_the_next_one_starts_anew()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            for (var i = 0; i < 7; i++)
            {
                questions.WarnReadableKeyFile($"/home/me/key{i}");
            }
            throw new SshException(SshFailure.LoginRefused, "mock");
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);
        Assert.Contains("/home/me/key4", Tab.Message!.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("/home/me/key5", Tab.Message.Text, StringComparison.Ordinal);

        _services.Ssh.Login = (_, _) => throw new SshException(SshFailure.Unreachable, "mock");
        Tab.Input.Choose(MessageAction.ConnectAgain);
        _services.Ui.RunUntil(() =>
            Tab.Message.Text == Messages.Format(UiText.FailureUnreachable, "me@river")
        );
    }

    [Theory]
    [InlineData("/home/me/known\n_hosts", "/home/me/known _hosts")]
    [InlineData(null, null)]
    public void A_host_that_was_not_remembered_is_said_once_connected(string? path, string? shown)
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions.WarnHostNotRemembered(path);
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Warning);

        Assert.Equal(
            shown is null
                ? Messages.Get(UiText.SessionHostNotRememberedNoFile)
                : Messages.Format(UiText.SessionHostNotRemembered, shown),
            Tab.Message!.Text
        );
        Assert.Equal([MessageAction.Dismiss], Tab.Message.Actions);
    }

    /// <summary>Both notices of a login show, and neither is left for the next one.</summary>
    [Fact]
    public void Both_notices_follow_a_failure_and_the_next_login_starts_anew()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions.WarnReadableKeyFile("/home/me/key");
            questions.WarnHostNotRemembered("/home/me/known_hosts");
            throw new SshException(SshFailure.LoginRefused, "mock");
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);
        Assert.Equal(
            string.Join(
                "\n\n",
                Messages.Format(UiText.FailureLoginRefused, "me@river"),
                Messages.Format(UiText.SessionHostNotRemembered, "/home/me/known_hosts"),
                Messages.Format(UiText.SessionReadableKeyFile, "/home/me/key")
            ),
            Tab.Message!.Text
        );

        _services.Ssh.Login = (_, _) => throw new SshException(SshFailure.Unreachable, "mock");
        Tab.Input.Choose(MessageAction.ConnectAgain);
        _services.Ui.RunUntil(() =>
            Tab.Message.Text == Messages.Format(UiText.FailureUnreachable, "me@river")
        );
    }

    [Theory]
    [InlineData(SshCertificateProblem.Missing, UiText.AskNoCertificateText)]
    [InlineData(SshCertificateProblem.UnknownAuthority, UiText.AskCertificateAuthorityText)]
    [InlineData(SshCertificateProblem.OtherName, UiText.AskCertificateNameText)]
    [InlineData(SshCertificateProblem.OutsideValidity, UiText.AskCertificateTimeText)]
    [InlineData(SshCertificateProblem.UnsupportedCondition, UiText.AskCertificateConditionText)]
    [InlineData(SshCertificateProblem.OtherPort, UiText.AskCertificatePortText)]
    public void Each_problem_of_a_certificate_has_a_text(
        SshCertificateProblem problem,
        UiText expected
    )
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions.TrustOtherKeyAsync(
                new SshHostKeyWarning(FakeSsh.HostKey, [], problem),
                cancel
            );
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Assert.Equal(
            $"{Messages.Format(expected, "me@river")}\n{Messages.Get(UiText.AskCertificateText)}",
            Tab.Question!.Text
        );
        Assert.Equal(QuestionDefault.None, Tab.Question.Default);
    }

    /// <summary>No reason hides another one.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void The_reason_of_a_certificate_shows_beside_every_other_one(
        bool known,
        bool unreadable
    )
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions.TrustOtherKeyAsync(
                new SshHostKeyWarning(
                    FakeSsh.HostKey,
                    known ? [FakeSsh.HostKey with { Type = "ssh-mock" }] : [],
                    SshCertificateProblem.OutsideValidity
                )
                {
                    HasUnreadable = unreadable,
                },
                cancel
            );
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        var text = Tab.Question!.Text!;
        Assert.Contains(
            Messages.Format(UiText.AskCertificateTimeText, "me@river"),
            text,
            StringComparison.Ordinal
        );
        Assert.Contains(
            Messages.Format(
                known ? UiText.AskOtherKeyText : UiText.AskUnreadableKeyText,
                "me@river"
            ),
            text,
            StringComparison.Ordinal
        );
        Assert.Equal(known, Tab.Question.Quote!.Contains("ssh-mock", StringComparison.Ordinal));
        Assert.Equal(
            known && unreadable,
            text.Contains(
                Messages.Format(UiText.AskUnreadableLineText, "me@river"),
                StringComparison.Ordinal
            )
        );
    }

    /// <summary>Certificates leave no line, so the user can have connected many times.</summary>
    [Theory]
    [InlineData(false, UiText.AskHostKeyText)]
    [InlineData(true, UiText.AskHostKeyAuthorityText)]
    public void A_new_host_is_called_new_only_without_an_authority(
        bool hasAuthority,
        UiText expected
    )
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions.TrustHostAsync(FakeSsh.HostKey, hasAuthority, cancel);
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Assert.Equal(Messages.Format(expected, "me@river", "ssh-ed25519"), Tab.Question!.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_changed_key_says_that_an_authority_did_not_vouch(bool hasAuthority)
    {
        _services.Ssh.Login = (_, _) =>
            throw new SshException(SshFailure.HostKeyChanged, "mock")
            {
                HostKey = FakeSsh.HostKey,
                HasAuthority = hasAuthority,
            };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);

        Assert.Equal(
            hasAuthority,
            Tab.Message!.Text.EndsWith(
                Messages.Get(UiText.FailureNotCertified),
                StringComparison.Ordinal
            )
        );
    }

    /// <summary>After the answer the notice would come too late for the secret.</summary>
    [Theory]
    [InlineData("password", true)]
    [InlineData("password", false)]
    [InlineData("password again", true)]
    [InlineData("new password", true)]
    [InlineData("passphrase", true)]
    [InlineData("host", true)]
    public void A_question_for_a_secret_says_first_that_the_key_was_replaced(
        string kind,
        bool isReplaced
    )
    {
        _services.Ssh.Login = async (questions, cancel) =>
        {
            if (isReplaced)
            {
                questions.WarnHostKeyReplaced(new("mock id", "ssh-ed25519", "SHA256:ca\n", null));
            }
            _ = kind switch
            {
                "password" => await questions.PasswordAsync(1, cancel),
                "password again" => await questions.PasswordAsync(2, cancel),
                "new password" => await questions.NewPasswordAsync("", 1, cancel),
                "passphrase" => await questions.PassphraseAsync("/home/me/key", [], 1, cancel),
                _ => (object?)
                    await questions.AnswerAsync(new("mock", "", [new("Code", true)]), cancel),
            };
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Assert.Equal(
            isReplaced,
            Tab.Question!.Text?.StartsWith(
                Messages.Format(UiText.AskHostKeyReplaced, "ssh-ed25519", "SHA256:ca"),
                StringComparison.Ordinal
            ) == true
        );
        Assert.Equal(
            kind == "password again",
            Tab.Question.Text?.EndsWith(
                Messages.Get(UiText.AskPasswordAgain),
                StringComparison.Ordinal
            ) == true
        );
    }

    [Theory]
    [InlineData(true, UiText.SessionMarkerIgnored)]
    [InlineData(false, UiText.SessionRevocationIgnored)]
    public void A_line_without_effect_is_named(bool hasUnknownMarker, UiText expected)
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions.WarnRevocationIgnored("/home/me/known_hosts", 7, hasUnknownMarker);
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Warning);

        Assert.Equal(Messages.Format(expected, 7, "/home/me/known_hosts"), Tab.Message!.Text);
    }

    [Fact]
    public void A_replaced_key_and_a_revocation_without_effect_are_named()
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions.WarnHostKeyReplaced(new("mock id", "ssh-ed25519", "SHA256:ca\n", null));
            questions.WarnRevocationIgnored("/home/me/known\nhosts", 7, false);
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Warning);

        Assert.Equal(
            Messages.Format(UiText.SessionHostKeyReplaced, "ssh-ed25519", "SHA256:ca")
                + "\n\n"
                + Messages.Format(UiText.SessionRevocationIgnored, 7, "/home/me/known hosts"),
            Tab.Message!.Text
        );
        Tab.Input.Choose(MessageAction.Dismiss);
        Assert.Null(Tab.Message);
    }

    [Fact]
    public void A_revoked_authority_is_named_and_not_the_hosts_key()
    {
        _services.Ssh.Login = (_, _) =>
            throw new SshException(SshFailure.HostKeyRevoked, "mock")
            {
                HostKey = FakeSsh.HostKey,
                RevokedAuthority = FakeSsh.HostKey with { Fingerprint = "SHA256:ca" },
            };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);

        Assert.Equal(
            Messages.Format(UiText.FailureAuthorityRevoked, "me@river", "ssh-ed25519", "SHA256:ca"),
            Tab.Message!.Text
        );
    }

    /// <summary>A session can end before anyone has read them. What the user has dismissed stays away.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task The_notices_stay_when_the_session_ends(bool lost, bool dismissed)
    {
        _services.Ssh.Login = (questions, _) =>
        {
            questions.WarnReadableKeyFile("/home/me/key");
            questions.WarnHostNotRemembered("/home/me/known_hosts");
            return Task.CompletedTask;
        };
        Open();
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Warning);
        var notices = Tab.Message!.Text;
        if (dismissed)
        {
            Tab.Input.Choose(MessageAction.Dismiss);
        }
        var pending = _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => pending.IsCompletedSuccessfully);
        var shell = await pending;
        if (lost)
        {
            shell.Lose();
        }
        else
        {
            shell.End(new Core.Terminal.ProgramExit(0, null));
        }
        _services.Ui.RunUntil(() =>
            Tab.Message?.Actions.Contains(MessageAction.ConnectAgain) == true
        );

        var end = Messages.Get(lost ? UiText.SessionLost : UiText.SessionEnded);
        Assert.Equal(dismissed ? end : $"{end}\n\n{notices}", Tab.Message!.Text);
    }

    /// <summary>The name is the authority's text: it is cleaned, cut, last and in quotation marks.</summary>
    [Fact]
    public void The_status_bar_names_the_certificate_and_its_authority()
    {
        _services.Ssh.Certificate = new SshHostCertificate(
            "host\n\u202E\" " + new string('x', 100),
            "ssh-ed25519",
            "SHA256:ca",
            null
        );
        Open();
        _services.Ui.RunUntil(() => _view.Protection.Text is not null);

        Assert.Equal(
            Messages.Format(
                UiText.ProtectionCertificate,
                Messages.Format(UiText.ProtectionHybrid, FakeSsh.Hybrid),
                "SHA256:ca",
                "\"host \\\" " + new string('x', 53) + "...\""
            ),
            _view.Protection.Text
        );
        Assert.False(_view.Protection.Warning);
    }

    [Fact]
    public void A_known_key_that_cannot_be_read_has_a_text_of_its_own()
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions.TrustOtherKeyAsync(
                new SshHostKeyWarning(FakeSsh.HostKey, [], null) { HasUnreadable = true },
                cancel
            );
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        var form = Tab.Question!;
        Assert.Equal(Messages.Format(UiText.AskUnreadableKeyText, "me@river"), form.Text);
        Assert.Equal("ssh-ed25519 SHA256:abc", form.Quote);
        Assert.Equal(QuestionDefault.None, form.Default);
    }

    /// <summary>
    /// The host writes the labels of the fields: without the line it could ask for a passphrase in the words of
    /// the program.
    /// </summary>
    [Theory]
    [InlineData("", "", 1)]
    [InlineData("Unlock Key", "Log in with the key id_ed25519", 1)]
    [InlineData("", "Welcome", 0)]
    public void A_question_of_the_host_says_so_beside_its_fields(
        string title,
        string instruction,
        int fields
    )
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions.AnswerAsync(
                new SshInteractiveRequest(
                    title,
                    instruction,
                    [
                        .. Enumerable.Repeat(
                            new SshInteractiveQuestion("Passphrase", Secret: true),
                            fields
                        ),
                    ]
                ),
                cancel
            );
        Open();
        _services.Ui.RunUntil(() => Tab.Question is not null);

        Assert.Equal(
            fields == 0 ? null : Messages.Format(UiText.AskHostFields, "me@river"),
            Tab.Question!.Hint
        );
        Assert.Equal(fields, Tab.Question.Fields.Count);
    }

    private void Open() => _controller.Open(Destination.Parse("river")!);
}
