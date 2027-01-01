using System.Collections.Concurrent;
using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Session;

/// <summary>
/// The order in which the tab hears of an attempt. The tab drops the notices of the last login with the state
/// <see cref="SessionConnecting"/>, so nothing of a login may come before it.
/// </summary>
public sealed class SessionStartTests : IDisposable, ISessionListener
{
    private static readonly string[] _login =
    [
        "banner ",
        "SessionConnecting",
        "banner hello",
        "noted",
        "noted",
        "noted",
        "noted",
    ];

    private readonly Services _services = new();
    private readonly List<string> _heard = [];

    public void Dispose() => _services.Dispose();

    void ISessionListener.StateChanged(SessionState state) => _heard.Add(state.GetType().Name);

    void ISessionListener.BannerChanged(IReadOnlyList<HostBanner> banners) =>
        _heard.Add($"banner {string.Join('|', banners.Select(each => each.Text))}");

    void ISessionListener.Resolved(HostPlan plan) { }

    void ISessionListener.Noted(Action<LoginNotices> add) => _heard.Add("noted");

    void ISessionListener.Asked(SessionQuestion question) => _heard.Add("asked");

    void ISessionListener.Settled(SessionQuestion question) { }

    void ISessionListener.AgentPaused(SshAgentPause pause) { }

    void ISessionListener.AgentPauseEnded(SshAgentPause pause) { }

    void ISessionListener.UpdateReady() { }

    void ISessionListener.OutputHidden(HiddenOutput hidden) { }

    void ISessionListener.Copied(string text, ClipboardKind kind) { }

    /// <summary>The login says everything before its start returns, and so does the next one.</summary>
    [Fact]
    public async Task A_login_that_is_quicker_than_its_start_follows_the_state()
    {
        var destination = new Destination("host", "me");
        var session = Create(
            (attempt, questions) =>
            {
                questions.ShowBanner("hello");
                questions.WarnReadableKeyFile("/home/me/key");
                questions.WarnHostNotRemembered(null);
                questions.WarnHostKeyReplaced(new("mock id", "ssh-ed25519", "SHA256:ca", null));
                questions.WarnRevocationIgnored("/home/me/known_hosts", 7, false);
                return attempt.Start(destination, questions);
            }
        );

        Assert.True(session.Start(ColorSchemes.All[0].Terminal));
        RunUntil(nameof(SessionConnected));
        Assert.Equal([.. _login, nameof(SessionConnected)], _heard);

        _heard.Clear();
        (await _services.Ssh.NextConnection().Shell).End(null);
        RunUntil(nameof(SessionEnded));
        _heard.Clear();
        session.ConnectAgain();
        RunUntil(nameof(SessionConnected));
        Assert.Equal([.. _login, nameof(SessionConnected)], _heard);
    }

    /// <summary>The program ends, and no login will ever change the state.</summary>
    [Fact]
    public void An_attempt_that_does_not_start_leaves_no_session_that_connects()
    {
        var starts = new ConcurrentQueue<bool>();
        var session = Create(
            (_, _) =>
            {
                starts.Enqueue(false);
                return false;
            }
        );

        Assert.True(session.Start(ColorSchemes.All[0].Terminal));
        RunUntil(nameof(SessionCanceled));

        Assert.Equal(["banner ", "SessionConnecting", "SessionCanceled"], _heard);
        Assert.Single(starts);
    }

    private TerminalSession Create(Func<SshAttempt, SessionQuestions, bool> starting) =>
        new(_services.App, new Destination("host", "me"), this, new FakePictures())
        {
            Starting = starting,
        };

    private void RunUntil(string last) =>
        _services.Ui.RunUntil(() => _heard.LastOrDefault() == last);
}
