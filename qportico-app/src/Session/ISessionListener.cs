using QPortico.App.Connection;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Session;

/// <summary>Follows a session. Called on the UI thread.</summary>
internal interface ISessionListener
{
    /// <summary>The state changed.</summary>
    void StateChanged(SessionState state);

    /// <summary>A login needs an answer.</summary>
    void Asked(SessionQuestion question);

    /// <summary>A question was answered or is no longer needed.</summary>
    void Settled(SessionQuestion question);

    /// <summary>The banners of the login changed.</summary>
    /// <param name="banners">All of them; none when a new attempt starts.</param>
    void BannerChanged(IReadOnlyList<HostBanner> banners);

    /// <summary>The configuration files are read: from here on the real host is known. Comes before any question.</summary>
    void Resolved(HostPlan plan);

    /// <summary>There is something the user has to read once the login has ended.</summary>
    /// <param name="add">Adds it.</param>
    void Noted(Action<LoginNotices> add);

    /// <summary>The host gets no signature of the agent, and the user no question, for a while.</summary>
    void AgentPaused(SshAgentPause pause);

    /// <summary>That has ended.</summary>
    void AgentPauseEnded(SshAgentPause pause);

    /// <summary>
    /// <see cref="TerminalSession.Take"/> has something new. Not called again before it was called.
    /// </summary>
    void UpdateReady();

    /// <summary>A control string hides the output, or the output shows again.</summary>
    /// <param name="hidden">What hides it.</param>
    void OutputHidden(HiddenOutput hidden);

    /// <summary>The text the user asked to copy; not empty.</summary>
    /// <param name="text">The text.</param>
    /// <param name="kind">Where it goes.</param>
    void Copied(string text, ClipboardKind kind);
}
