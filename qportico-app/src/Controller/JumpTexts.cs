using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.Core.Ssh;

namespace QPortico.App.Controller;

/// <summary>What the user reads about a jump host.</summary>
internal static class JumpTexts
{
    /// <summary>Says that a host is a jump host, and for which destination.</summary>
    internal static string Role(SshTarget jumpHost, Destination destination) =>
        Messages.Format(UiText.JumpHostRole, Destination.Of(jumpHost), destination);

    /// <summary>The connection to a jump host was lost, and the session with it.</summary>
    internal static string Lost(SshTarget jumpHost, Destination destination) =>
        Messages.Format(UiText.SessionJumpHostLost, Destination.Of(jumpHost), destination);

    /// <summary>A certificate vouched for the changed key of a jump host.</summary>
    /// <param name="jumpHost">The jump host.</param>
    /// <param name="type">The type of the authority's key, cleaned.</param>
    /// <param name="fingerprint">Its fingerprint, cleaned.</param>
    internal static string KeyReplaced(SshTarget jumpHost, string type, string fingerprint) =>
        Messages.Format(UiText.SessionJumpKeyReplaced, type, fingerprint, Destination.Of(jumpHost));

    /// <summary>Names the key file, and each other host that the unlocked key logs in to.</summary>
    internal static string Passphrase(PassphraseQuestion question)
    {
        var text = Messages.Format(UiText.AskPassphraseText, SessionTexts.CleanPath(question.Path));
        return question.AlsoFor.Count == 0
            ? text
            : text
                + "\n\n"
                + Messages.Format(
                    UiText.AskPassphraseAlsoFor,
                    string.Join(", ", question.AlsoFor.Select(Destination.Of))
                );
    }

    /// <summary>Says why the way to the destination fails; null for a failure any host can have.</summary>
    internal static string? Failure(SshException reason, Destination destination) =>
        reason switch
        {
            { Failure: SshFailure.JumpLoop, JumpHost: { } twice } => Messages.Format(
                UiText.FailureJumpLoop,
                destination,
                Destination.Of(twice)
            ),
            { Failure: SshFailure.JumpLoop } => Messages.Format(
                UiText.FailureJumpTooMany,
                destination,
                SshJump.MostHosts
            ),
            { Failure: SshFailure.RequestRefused, JumpHost: { } jumpHost } => Messages.Format(
                UiText.FailureJumpRefused,
                Destination.Of(jumpHost),
                destination
            ),
            _ => null,
        };
}
