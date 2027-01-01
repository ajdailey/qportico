using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Core.Util;

namespace QPortico.App.Controller;

/// <summary>The messages and questions of a session. Text from the host is cleaned here.</summary>
internal static class SessionTexts
{
    /// <summary>The most characters of a certificate's name in the status bar.</summary>
    private const int _longestCertificate = 60;

    /// <summary>Returns the message a state shows without the notices, or null.</summary>
    internal static SessionMessage? Message(SessionState state, Destination destination)
    {
        MessageAction[] again = [MessageAction.ConnectAgain, MessageAction.CloseTab];
        return state switch
        {
            SessionConnecting => new(
                Messages.Format(UiText.SessionConnecting, destination),
                MessageSeverity.Information,
                [MessageAction.Cancel]
            ),
            SessionConnected connected => ProtectionTexts.Weak(connected.Protection) is { } weak
                ? new(weak, MessageSeverity.Warning, [MessageAction.Dismiss])
                : null,
            SessionEnded ended => new(End(ended), MessageSeverity.Information, again),
            SessionLost { Program: { } program } => new(
                CommandTexts.Lost(program, destination),
                MessageSeverity.Error,
                again
            ),
            SessionLost { JumpHost: { } jumpHost } => new(
                JumpTexts.Lost(jumpHost, destination),
                MessageSeverity.Error,
                again
            ),
            SessionLost => new(Messages.Get(UiText.SessionLost), MessageSeverity.Error, again),
            SessionCanceled => new(
                Messages.Get(UiText.SessionCanceled),
                MessageSeverity.Information,
                again
            ),
            SessionFailed failed => new(
                Failure(failed.Reason, destination),
                MessageSeverity.Error,
                again
            ),
            SessionNotStarted { Reason: var reason } => new(
                ConfigTexts.Failure(reason, destination),
                MessageSeverity.Error,
                again
            ),
            _ => new(
                Messages.Get(UiText.SessionBroken),
                MessageSeverity.Error,
                [MessageAction.CloseTab]
            ),
        };
    }

    /// <summary>Returns the message about output that does not show, or null.</summary>
    internal static SessionMessage? Hidden(HiddenOutput hidden) =>
        hidden == HiddenOutput.None
            ? null
            : new SessionMessage(
                Messages.Get(
                    hidden == HiddenOutput.Picture
                        ? UiText.SessionPictureArriving
                        : UiText.SessionOutputHidden
                ),
                MessageSeverity.Information,
                [MessageAction.ShowOutput]
            );

    /// <summary>Names a connection's protection for the status bar, and the host's certificate.</summary>
    internal static string Protection(SshProtection protection)
    {
        var text = Messages.Format(
            protection.Level == KeyExchangeProtection.Classical
                ? UiText.ProtectionClassical
                : UiText.ProtectionHybrid,
            Name(protection)
        );
        return protection.Certificate is { } certificate
            ? Messages.Format(
                UiText.ProtectionCertificate,
                text,
                Short(certificate.AuthorityFingerprint),
                HostText.Quote(HostText.Clean(certificate.Id, new(_longestCertificate)))
            )
            : text;
    }

    /// <summary>
    /// Returns the form of a login's question. One of a jump host names that host in place of the destination, and
    /// says what it is. One that asks for a secret says first that a certificate has replaced the host's known key:
    /// afterwards the user could only regret the answer.
    /// </summary>
    /// <param name="question">The question.</param>
    /// <param name="destination">Where the session goes.</param>
    /// <param name="replaced">The certificate that vouched for the host's changed key; null when none had to.</param>
    /// <param name="keys">The shortcut that moves the focus into a question that comes unasked.</param>
    internal static QuestionForm Form(
        SessionQuestion question,
        Destination destination,
        SshHostCertificate? replaced,
        string keys
    )
    {
        if (question is AgentUseQuestion agent)
        {
            return AgentTexts.Form(agent.Use, destination, keys);
        }
        var jumpHost = question.JumpHost;
        var form = Form(question, jumpHost is null ? destination : Destination.Of(jumpHost));
        string?[] texts =
        [
            jumpHost is null ? null : JumpTexts.Role(jumpHost, destination),
            replaced is null || question is TrustQuestion
                ? null
                : Messages.Format(
                    UiText.AskHostKeyReplaced,
                    Short(replaced.AuthorityType),
                    Short(replaced.AuthorityFingerprint)
                ),
            form.Text,
        ];
        var text = string.Join("\n\n", texts.OfType<string>());
        return form with { Text = text.Length == 0 ? null : text };
    }

    private static QuestionForm Form(SessionQuestion question, Destination destination) =>
        question switch
        {
            HostKeyQuestion { Key: var key, HasAuthority: var hasAuthority } => new(
                Messages.Get(UiText.AskHostKeyTitle),
                UiText.ButtonTrust,
                UiText.ButtonCancel
            )
            {
                Text = Messages.Format(
                    hasAuthority ? UiText.AskHostKeyAuthorityText : UiText.AskHostKeyText,
                    destination,
                    Short(key.Type)
                ),
                Quote = Short(key.Fingerprint),
                Hint = WithAlias(key, Messages.Get(UiText.AskHostKeyHint)),
                Alternative = UiText.ButtonConnectOnce,
                Default = QuestionDefault.Decline,
            },
            OtherKeyQuestion { Warning: var warning } => Form(warning, destination),
            PasswordQuestion { Attempt: var attempt } => new(
                Messages.Format(UiText.AskPasswordTitle, destination),
                UiText.ButtonLogIn,
                UiText.ButtonCancel
            )
            {
                Text = attempt > 1 ? Messages.Get(UiText.AskPasswordAgain) : null,
                Fields = [new(Messages.Get(UiText.AskPasswordField), Secret: true)],
            },
            RouteQuestion { Doubt: var doubt } => ConfigTexts.Form(doubt, destination),
            ProgramQuestion { Program: var program } => CommandTexts.Form(program, destination),
            ProxyPasswordQuestion proxy => ProxyTexts.Form(proxy),
            NewPasswordQuestion fresh => Form(fresh, destination),
            PassphraseQuestion { Attempt: var attempt } passphrase => new(
                Messages.Get(UiText.AskPassphraseTitle),
                UiText.ButtonLogIn,
                UiText.ButtonSkipKey
            )
            {
                Text = JumpTexts.Passphrase(passphrase),
                Hint = attempt > 1 ? Messages.Get(UiText.AskPassphraseAgain) : null,
                Fields = [new(Messages.Get(UiText.AskPassphraseField), Secret: true)],
            },
            HostQuestion { Request: var request } => Form(request, destination),
            _ => throw new ArgumentException(question.GetType().Name, nameof(question)),
        };

    /// <summary>Returns the form that asks before a paste of several lines.</summary>
    internal static QuestionForm PasteForm(string text) =>
        new(Messages.Get(UiText.AskPasteTitle), UiText.ButtonPaste, UiText.ButtonCancel)
        {
            Text = Messages.Format(
                UiText.AskPasteText,
                LineEnds(text) + (text[^1] is '\r' or '\n' ? 0 : 1)
            ),
            Quote = Long(text),
            Default = QuestionDefault.Decline,
        };

    /// <summary>Counts the line ends of a text; a carriage return and line feed are one.</summary>
    internal static int LineEnds(string text)
    {
        var ends = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (
                text[i] == '\n'
                || (text[i] == '\r' && (i + 1 == text.Length || text[i + 1] != '\n'))
            )
            {
                ends++;
            }
        }
        return ends;
    }

    /// <summary>The strong warning about a key where another one was expected.</summary>
    private static QuestionForm Form(SshHostKeyWarning warning, Destination destination)
    {
        var isKnown = warning.Known.Count > 0;
        var shown = Key(warning.Shown);
        return new(Messages.Get(UiText.AskOtherKeyTitle), UiText.ButtonTrust, UiText.ButtonCancel)
        {
            Text = WarningText(warning, destination),
            Quote = isKnown
                ? Messages.Format(
                    UiText.AskOtherKeyQuote,
                    shown,
                    string.Join('\n', warning.Known.Select(Key))
                )
                : shown,
            Hint = WithAlias(warning.Shown, Messages.Get(UiText.AskOtherKeyHint)),
            Alternative = UiText.ButtonConnectOnce,
            Default = QuestionDefault.None,
        };
    }

    /// <summary>
    /// Says first that the key counts for more than this host, when it is kept under another name.
    /// </summary>
    private static string WithAlias(SshHostKey key, string text) =>
        Alias(key) is { } alias ? $"{alias}\n\n{text}" : text;

    private static string? Alias(SshHostKey? key) =>
        key?.KeyName is { } name ? Messages.Format(UiText.HostKeyAlias, Short(name)) : null;

    /// <summary>Every reason for the warning: one alone could hide that a certificate was due.</summary>
    private static string WarningText(SshHostKeyWarning warning, Destination destination)
    {
        var certificate = warning.Certificate is { } problem
            ? Messages.Format(CertificateText(problem), destination)
            : null;
        if (warning.Known.Count > 0)
        {
            string?[] reasons =
            [
                Messages.Format(UiText.AskOtherKeyText, destination),
                certificate,
                warning.HasUnreadable
                    ? Messages.Format(UiText.AskUnreadableLineText, destination)
                    : null,
            ];
            return string.Join('\n', reasons.OfType<string>());
        }
        if (warning.HasUnreadable || certificate is null)
        {
            var unreadable = Messages.Format(UiText.AskUnreadableKeyText, destination);
            return certificate is null ? unreadable : $"{certificate}\n{unreadable}";
        }
        return $"{certificate}\n{Messages.Get(UiText.AskCertificateText)}";
    }

    /// <summary>Says why no certificate counts.</summary>
    private static UiText CertificateText(SshCertificateProblem problem) =>
        problem switch
        {
            SshCertificateProblem.UnknownAuthority => UiText.AskCertificateAuthorityText,
            SshCertificateProblem.OtherName => UiText.AskCertificateNameText,
            SshCertificateProblem.OutsideValidity => UiText.AskCertificateTimeText,
            SshCertificateProblem.UnsupportedCondition => UiText.AskCertificateConditionText,
            SshCertificateProblem.OtherPort => UiText.AskCertificatePortText,
            _ => UiText.AskNoCertificateText,
        };

    private static QuestionForm Form(NewPasswordQuestion question, Destination destination)
    {
        var prompt = Long(question.Prompt);
        return new(
            Messages.Format(UiText.AskNewPasswordTitle, destination),
            UiText.ButtonLogIn,
            UiText.ButtonCancel
        )
        {
            Text = Messages.Get(
                question.Differed ? UiText.AskNewPasswordDiffers
                : question.Attempt > 1 ? UiText.AskNewPasswordAgain
                : UiText.AskNewPasswordText
            ),
            QuoteLabel = prompt.Length == 0 ? null : Messages.Get(UiText.AskHostMark),
            Quote = prompt.Length == 0 ? null : prompt,
            Fields =
            [
                new(Messages.Get(UiText.AskNewPasswordField), Secret: true),
                new(Messages.Get(UiText.AskNewPasswordRepeat), Secret: true),
            ],
        };
    }

    private static string Key(SshHostKey key) => $"{Short(key.Type)} {Short(key.Fingerprint)}";

    private static QuestionForm Form(SshInteractiveRequest request, Destination destination)
    {
        var text = Long(request.Title + "\n" + request.Instruction);
        return new(
            Messages.Format(UiText.AskHostTitle, destination),
            UiText.ButtonLogIn,
            UiText.ButtonCancel
        )
        {
            QuoteLabel = Messages.Get(UiText.AskHostMark),
            Quote = text.Length == 0 ? null : text,
            // Next to the fields, whose labels are the host's: it could write "Passphrase for your key".
            Hint =
                request.Questions.Count == 0
                    ? null
                    : Messages.Format(UiText.AskHostFields, destination),
            Fields =
            [
                .. request.Questions.Select(question => new QuestionField(
                    Mnemonics.Literal(Short(question.Text)),
                    question.Secret
                )),
            ],
        };
    }

    private static string End(SessionEnded ended) =>
        ended.Exit switch
        {
            { Signal: { } signal } => Messages.Format(UiText.SessionEndedSignal, Short(signal)),
            { Status: not 0 and var status } => Messages.Format(UiText.SessionEndedStatus, status),
            _ => Messages.Get(UiText.SessionEnded),
        };

    /// <summary>Says why it failed. The message of the exception is for the log only.</summary>
    private static string Failure(SshException reason, Destination destination) =>
        (
            JumpTexts.Failure(reason, destination)
            ?? (
                reason.JumpHost is { } jumpHost
                    ? $"{HostFailure(reason, Destination.Of(jumpHost))}\n{JumpTexts.Role(jumpHost, destination)}"
                    : HostFailure(reason, destination)
            )
        ) + CommandTexts.Errors(reason);

    /// <param name="reason">Why.</param>
    /// <param name="destination">The host at which it failed.</param>
    private static string HostFailure(SshException reason, Destination destination) =>
        reason.Failure switch
        {
            SshFailure.HostKeyChanged when reason.HasAuthority => KeyFailure(
                UiText.FailureHostKeyChanged,
                reason,
                destination
            )
                + "\n"
                + Messages.Get(UiText.FailureNotCertified),
            SshFailure.HostKeyChanged => KeyFailure(
                UiText.FailureHostKeyChanged,
                reason,
                destination
            ),
            SshFailure.HostKeyRevoked when reason.RevokedAuthority is { } authority =>
                Messages.Format(
                    UiText.FailureAuthorityRevoked,
                    destination,
                    Short(authority.Type),
                    Short(authority.Fingerprint)
                ),
            SshFailure.HostKeyRevoked => KeyFailure(
                UiText.FailureHostKeyRevoked,
                reason,
                destination
            ),
            SshFailure.HostKeyUnknown => KeyFailure(
                UiText.FailureHostKeyUnknown,
                reason,
                destination
            ),
            SshFailure.KnownHostsUnreadable or SshFailure.RevokedKeysUnreadable => Messages.Format(
                reason.Failure == SshFailure.KnownHostsUnreadable
                    ? UiText.FailureKnownHostsUnreadable
                    : UiText.FailureRevokedKeysUnreadable,
                destination,
                HostText.Clean(reason.FilePath ?? "?", new(HostTextLength.Question))
            ),
            SshFailure.UnsupportedVersion => Messages.Format(
                UiText.FailureUnsupportedVersion,
                destination,
                Short(reason.HostVersion ?? "?")
            ),
            SshFailure.LoginRefused when reason.HasSkippedKerberos => Messages.Format(
                UiText.FailureLoginRefused,
                destination
            )
                + "\n"
                + Messages.Get(UiText.FailureKerberosSkipped),
            SshFailure.TimedOut when reason is { Limit: { } limit, Proxy: null } => Messages.Format(
                UiText.FailureTimedOutAfter,
                destination,
                limit.TotalSeconds
            ),
            var failure => ProxyTexts.Failure(reason, destination.ToString())
                ?? CommandTexts.Failure(reason, destination)
                ?? Messages.Format(PlainFailure(failure), destination),
        };

    private static string KeyFailure(UiText text, SshException reason, Destination destination) =>
        Messages.Format(
            text,
            destination,
            Short(reason.HostKey?.Type ?? "?"),
            Short(reason.HostKey?.Fingerprint ?? "?")
        ) + (Alias(reason.HostKey) is { } alias ? $"\n{alias}" : "");

    private static UiText PlainFailure(SshFailure failure) =>
        failure switch
        {
            SshFailure.Unreachable => UiText.FailureUnreachable,
            SshFailure.TimedOut => UiText.FailureTimedOut,
            SshFailure.HostNotTrusted => UiText.FailureHostNotTrusted,
            SshFailure.NoCommonAlgorithm => UiText.FailureNoCommonAlgorithm,
            SshFailure.ProtectionTooWeak => UiText.FailureProtectionTooWeak,
            SshFailure.LoginRefused => UiText.FailureLoginRefused,
            SshFailure.RequestRefused => UiText.FailureRequestRefused,
            SshFailure.ConnectionLost => UiText.FailureConnectionLost,
            _ => UiText.FailureOther,
        };

    private static string Name(SshProtection protection) => Short(protection.KeyExchange);

    internal static string Short(string text) => HostText.Clean(text, new(HostTextLength.Name));

    /// <summary>Cleans the path of a file.</summary>
    internal static string CleanPath(string path) =>
        HostText.Clean(path, new(HostTextLength.Question));

    private static string Long(string text) =>
        HostText.Clean(text, new(HostTextLength.Question, Lines: true));
}
