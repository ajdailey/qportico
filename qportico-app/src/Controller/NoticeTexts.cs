using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>Joins the notices of a login to the message of the session's state.</summary>
internal static class NoticeTexts
{
    /// <summary>The most key files a message names.</summary>
    private const int _mostKeyFiles = 5;

    /// <summary>
    /// Returns the message a state shows, or null. Every one after the login also has the notices of the
    /// login: a session can end before anyone has read them.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="destination">Where the session goes.</param>
    /// <param name="notices">Those of this login that the user has not dismissed.</param>
    /// <param name="isStateRead">Whether the user has dismissed the message since the state changed.</param>
    internal static SessionMessage? Message(
        SessionState state,
        Destination destination,
        LoginNotices notices,
        bool isStateRead = false
    )
    {
        var message = isStateRead ? null : SessionTexts.Message(state, destination);
        if (notices.IsEmpty || state is SessionConnecting)
        {
            return message;
        }
        var warnings = Warnings(notices).ToList();
        var tunnels = TunnelTexts.All(notices.Tunnels, state is SessionConnected);
        var isPlain = warnings.Count == 0 && !tunnels.Any(each => each.IsWarning);
        warnings.AddRange(tunnels.Select(each => each.Text));
        if (notices.IsHostChanged)
        {
            warnings.Add(Messages.Get(UiText.SessionHostChanged));
        }
        if (warnings.Count == 0)
        {
            return message;
        }
        var warning = string.Join("\n\n", warnings);
        return message is null
            ? new(
                warning,
                isPlain ? MessageSeverity.Information : MessageSeverity.Warning,
                [MessageAction.Dismiss]
            )
            : message with
            {
                Text = message.Text + "\n\n" + warning,
            };
    }

    private static IEnumerable<string> Warnings(LoginNotices notices)
    {
        foreach (var (certificate, jumpHost) in notices.Replaced)
        {
            var (type, fingerprint) = (
                SessionTexts.Short(certificate.AuthorityType),
                SessionTexts.Short(certificate.AuthorityFingerprint)
            );
            yield return jumpHost is null
                ? Messages.Format(UiText.SessionHostKeyReplaced, type, fingerprint)
                : JumpTexts.KeyReplaced(jumpHost, type, fingerprint);
        }
        foreach (var weak in notices.WeakJumpHosts)
        {
            yield return ProtectionTexts.Weak(weak);
        }
        if (notices.IgnoredRevocation is { } ignored)
        {
            yield return Messages.Format(
                ignored.HasUnknownMarker
                    ? UiText.SessionMarkerIgnored
                    : UiText.SessionRevocationIgnored,
                ignored.Number,
                SessionTexts.CleanPath(ignored.File)
            );
        }
        if (notices.HostNotRemembered)
        {
            yield return notices.KnownHostsFile is { } file
                ? Messages.Format(UiText.SessionHostNotRemembered, SessionTexts.CleanPath(file))
                : Messages.Get(UiText.SessionHostNotRememberedNoFile);
        }
        if (notices.ReadableKeyFiles.Count > 0)
        {
            var files = notices.ReadableKeyFiles.Take(_mostKeyFiles).Select(SessionTexts.CleanPath);
            yield return Messages.Format(UiText.SessionReadableKeyFile, string.Join('\n', files));
        }
        if (ConfigTexts.Notes(notices) is { } notes)
        {
            yield return notes;
        }
    }
}
