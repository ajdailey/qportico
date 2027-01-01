using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Util;

namespace QPortico.App.Controller;

/// <summary>The question about a signature of the user's agent. Text of others is cleaned and quoted here.</summary>
internal static class AgentTexts
{
    /// <summary>The most characters of a name in the question.</summary>
    private const int _longest = 100;

    /// <summary>The most users of a certificate in the question.</summary>
    private const int _mostUsers = 5;

    /// <summary>Returns the question. What the signature is good for comes first, because it decides.</summary>
    /// <param name="use">The signature.</param>
    /// <param name="destination">The host whose connection asks.</param>
    /// <param name="keys">The shortcut that moves the focus into the question.</param>
    internal static QuestionForm Form(SshAgentUse use, Destination destination, string keys)
    {
        var comment = Clean(use.Comment);
        var key = $"{Clean(use.Key.Type)} {Clean(use.Key.Fingerprint)}";
        if (use.Certificate is { } certificate)
        {
            key += "\n" + Certificate(certificate);
        }
        var asker = destination.ToString();
        var isBehind = use.Behind.Count > 0;
        IEnumerable<string> parts =
        [
            .. use.IsAfterUnanswered ? [Messages.Get(UiText.AskAgentNew)] : (string[])[],
            Purpose(use.Purpose, isBehind ? Messages.Format(UiText.AskAgentBehind, asker) : asker),
            .. isBehind ? [Behind(use.Behind, asker)] : (string[])[],
        ];
        return new(
            Messages.Format(UiText.AskAgentTitle, destination),
            UiText.ButtonAllowOnce,
            UiText.ButtonRefuse
        )
        {
            Text = string.Join("\n\n", parts),
            QuoteLabel = Messages.Get(UiText.AskAgentKey),
            Quote = comment.Length == 0 ? key : $"{HostText.Quote(comment)}\n{key}",
            Hint = isBehind
                ? Messages.Format(UiText.AskAgentBehindHint, keys, asker)
                : Messages.Format(UiText.AskAgentHint, keys),
            Default = QuestionDefault.Decline,
            ComesUnasked = true,
        };
    }

    /// <summary>Returns the message about a time without questions.</summary>
    internal static SessionMessage Paused(SshAgentPause pause) =>
        new(
            Messages.Format(UiText.SessionAgentPaused, pause.Length.TotalMinutes),
            MessageSeverity.Warning,
            [MessageAction.AllowQuestions]
        );

    /// <summary>
    /// Names every host the agent was passed on to. Root on one can name any others after it, so the last one alone
    /// could hide the one that asks.
    /// </summary>
    private static string Behind(IReadOnlyList<SshKeyName> hosts, string asker) =>
        hosts.Count == 1
            ? Messages.Format(
                UiText.AskAgentBehindText,
                asker,
                Clean(hosts[0].Type),
                Clean(hosts[0].Fingerprint)
            )
            : string.Join(
                '\n',
                hosts
                    .Select((host, i) => $"{i + 1}. {Clean(host.Type)} {Clean(host.Fingerprint)}")
                    .Prepend(Messages.Format(UiText.AskAgentBehindSeveral, asker))
            );

    /// <summary>A certificate can open hosts that the plain key does not.</summary>
    private static string Certificate(SshAgentCertificate certificate)
    {
        var id = Quote(certificate.Id);
        var users = certificate.Users;
        return users.Count == 0
            ? Messages.Format(UiText.AskAgentCertificateNobody, id)
            : Messages.Format(
                UiText.AskAgentCertificate,
                id,
                string.Join(", ", users.Take(_mostUsers).Select(Quote))
                    + (users.Count > _mostUsers ? ", ..." : "")
            );
    }

    /// <param name="purpose">What the signature is good for.</param>
    /// <param name="asker">Where the program is that asks.</param>
    private static string Purpose(SshSigningPurpose purpose, string asker) =>
        purpose switch
        {
            SshLoginSigning { HostKey: { } host } login => Messages.Format(
                UiText.AskAgentLoginText,
                asker,
                Quote(login.User),
                Clean(host.Type),
                Clean(host.Fingerprint)
            ),
            SshLoginSigning { ClaimedKey: { } claimed } login => Messages.Format(
                UiText.AskAgentLoginClaimedText,
                asker,
                Quote(login.User),
                Clean(claimed.Type),
                Clean(claimed.Fingerprint)
            ),
            SshLoginSigning login => Messages.Format(
                UiText.AskAgentLoginAnywhereText,
                asker,
                Quote(login.User)
            ),
            SshDataSigning data => Messages.Format(
                UiText.AskAgentDataText,
                asker,
                Quote(data.Namespace)
            ),
            _ => Messages.Format(UiText.AskAgentUnknownText, asker),
        };

    private static string Quote(string text) => HostText.Quote(Clean(text));

    private static string Clean(string text) => HostText.Clean(text, new(_longest));
}
