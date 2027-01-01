using QPortico.App.Connection;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Core.Ssh;

namespace QPortico.App.Session;

/// <summary>A question of a login, open until it is answered or no longer needed.</summary>
internal abstract class SessionQuestion
{
    /// <summary>The jump host the question is about; null for the destination. Set before it is shown.</summary>
    internal SshTarget? JumpHost { get; set; }
}

/// <summary>A question with an answer of a type.</summary>
internal abstract class SessionQuestion<T> : SessionQuestion
{
    private readonly TaskCompletionSource<T> _answer = new(
        TaskCreationOptions.RunContinuationsAsynchronously
    );

    /// <summary>Completes with the answer.</summary>
    internal Task<T> Answered => _answer.Task;

    /// <summary>Answers. An answer that comes too late, or twice, is cleared.</summary>
    internal void Answer(T answer)
    {
        if (!_answer.TrySetResult(answer))
        {
            Clear(answer);
        }
    }

    /// <summary>Nobody waits any longer.</summary>
    internal async Task AbandonAsync()
    {
        if (!_answer.TrySetCanceled() && Answered.IsCompletedSuccessfully)
        {
            Clear(await Answered);
        }
    }

    private static void Clear(T answer)
    {
        var secrets = answer switch
        {
            SecretText secret => [secret],
            IReadOnlyList<SecretText> several => several,
            _ => [],
        };
        foreach (var secret in secrets)
        {
            secret.Dispose();
        }
    }
}

/// <summary>Whether to trust a host's key, and for how long.</summary>
internal abstract class TrustQuestion : SessionQuestion<SshTrust>;

/// <summary>Whether to trust the key of a host seen for the first time.</summary>
internal sealed class HostKeyQuestion(SshHostKey key, bool hasAuthority) : TrustQuestion
{
    internal SshHostKey Key => key;

    /// <summary>Whether an authority for every host is known and did not vouch.</summary>
    internal bool HasAuthority => hasAuthority;
}

/// <summary>Whether to trust a key where another one was expected.</summary>
internal sealed class OtherKeyQuestion(SshHostKeyWarning warning) : TrustQuestion
{
    internal SshHostKeyWarning Warning => warning;
}

/// <summary>Whether to connect without lines of the configuration that could have changed the route.</summary>
internal sealed class RouteQuestion(RouteDoubt doubt) : SessionQuestion<bool>
{
    internal RouteDoubt Doubt => doubt;
}

/// <summary>Whether to start the program that connects to the host.</summary>
internal sealed class ProgramQuestion(SshProgram program) : SessionQuestion<bool>
{
    internal SshProgram Program => program;
}

/// <summary>The password on the host.</summary>
internal sealed class PasswordQuestion(int attempt) : SessionQuestion<SecretText?>
{
    internal int Attempt => attempt;
}

/// <summary>The password on a proxy.</summary>
internal sealed class ProxyPasswordQuestion(SshProxy proxy, SshProxyLogin login, int attempt)
    : SessionQuestion<SecretText?>
{
    internal SshProxy Proxy => proxy;

    internal SshProxyLogin Login => login;

    internal int Attempt => attempt;
}

/// <summary>A new password, which the host demands.</summary>
internal sealed class NewPasswordQuestion(string prompt, int attempt) : SessionQuestion<SecretText?>
{
    /// <summary>The host's reason; untrusted, and can be empty.</summary>
    internal string Prompt => prompt;

    internal int Attempt => attempt;

    /// <summary>Whether the user typed two different ones, and is asked again.</summary>
    internal bool Differed { get; set; }
}

/// <summary>The passphrase of a key file.</summary>
internal sealed class PassphraseQuestion(string path, IReadOnlyList<SshTarget> alsoFor, int attempt)
    : SessionQuestion<SecretText?>
{
    internal string Path => path;

    /// <summary>The hosts behind this one that the unlocked key also logs in to.</summary>
    internal IReadOnlyList<SshTarget> AlsoFor => alsoFor;

    internal int Attempt => attempt;
}

/// <summary>Whether the user's agent may sign for the host, while the session runs.</summary>
internal sealed class AgentUseQuestion(SshAgentUse use) : SessionQuestion<bool>
{
    /// <summary>The least time to read it, because it comes unasked.</summary>
    internal static readonly TimeSpan TimeToRead = TimeSpan.FromSeconds(1);

    /// <summary>Since when the user can see it; null while the user cannot.</summary>
    private long? _seenAt;

    internal SshAgentUse Use => use;

    /// <summary>Notes that the user can see it from now on.</summary>
    /// <param name="clock">The clock; null when the user cannot.</param>
    internal void See(TimeProvider? clock) => _seenAt = clock?.GetTimestamp();

    /// <summary>Starts the time to read it again, if the user can see it.</summary>
    internal void Restart(TimeProvider clock) => See(_seenAt is null ? null : clock);

    /// <summary>
    /// Answers, but takes no yes right after the question showed: the host can open it under a click that was
    /// meant for its own output.
    /// </summary>
    /// <returns>Whether it was taken. If not, the question must be shown again.</returns>
    internal bool TryAnswer(bool isAllowed, TimeProvider clock)
    {
        if (isAllowed && (_seenAt is not { } since || clock.GetElapsedTime(since) < TimeToRead))
        {
            return false;
        }
        Answer(isAllowed);
        return true;
    }
}

/// <summary>What the host asks.</summary>
internal sealed class HostQuestion(SshInteractiveRequest request)
    : SessionQuestion<IReadOnlyList<SecretText>?>
{
    internal SshInteractiveRequest Request => request;
}

/// <summary>Passes the questions, banners and warnings of one host of an attempt to the UI thread.</summary>
internal sealed class SessionQuestions : ISshQuestions
{
    private readonly IUiDispatcher _ui;
    private readonly ISessionListener _listener;
    private readonly SessionBanners _banners;

    /// <summary>The jump host that asks; null for the destination.</summary>
    private readonly SshTarget? _jumpHost;

    /// <summary>Makes the questions of the destination.</summary>
    /// <param name="ui">Posts to the UI thread.</param>
    /// <param name="listener">Shows the questions.</param>
    internal SessionQuestions(IUiDispatcher ui, ISessionListener listener)
        : this(ui, listener, new SessionBanners(ui, listener), jumpHost: null) { }

    private SessionQuestions(
        IUiDispatcher ui,
        ISessionListener listener,
        SessionBanners banners,
        SshTarget? jumpHost
    ) => (_ui, _listener, _banners, _jumpHost) = (ui, listener, banners, jumpHost);

    public ISshQuestions ForJump(SshTarget host) =>
        new SessionQuestions(_ui, _listener, _banners, host);

    public ValueTask<SshTrust> TrustHostAsync(
        SshHostKey key,
        bool hasAuthority,
        CancellationToken cancel
    ) => AskAsync(new HostKeyQuestion(key, hasAuthority), cancel);

    public ValueTask<SshTrust> TrustOtherKeyAsync(
        SshHostKeyWarning warning,
        CancellationToken cancel
    ) => AskAsync(new OtherKeyQuestion(warning), cancel);

    public ValueTask<bool> AllowProgramAsync(SshProgram program, CancellationToken cancel) =>
        AskAsync(new ProgramQuestion(program), cancel);

    public ValueTask<SecretText?> PasswordAsync(int attempt, CancellationToken cancel) =>
        AskAsync(new PasswordQuestion(attempt), cancel);

    public ValueTask<SecretText?> ProxyPasswordAsync(
        SshProxy proxy,
        SshProxyLogin login,
        int attempt,
        CancellationToken cancel
    ) => AskAsync(new ProxyPasswordQuestion(proxy, login, attempt), cancel);

    public ValueTask<SecretText?> NewPasswordAsync(
        string prompt,
        int attempt,
        CancellationToken cancel
    ) => AskAsync(new NewPasswordQuestion(prompt, attempt), cancel);

    public ValueTask<SecretText?> PassphraseAsync(
        string path,
        IReadOnlyList<SshTarget> alsoFor,
        int attempt,
        CancellationToken cancel
    ) => AskAsync(new PassphraseQuestion(path, alsoFor, attempt), cancel);

    /// <summary>
    /// Asks the host's questions. A request without a question or a text, which many hosts send
    /// after a login, is answered at once.
    /// </summary>
    public ValueTask<IReadOnlyList<SecretText>?> AnswerAsync(
        SshInteractiveRequest request,
        CancellationToken cancel
    ) =>
        request.Questions.Count == 0
        && string.IsNullOrWhiteSpace(request.Title)
        && string.IsNullOrWhiteSpace(request.Instruction)
            ? ValueTask.FromResult<IReadOnlyList<SecretText>?>([])
            : AskAsync(new HostQuestion(request), cancel);

    public ValueTask<bool> AllowAgentUseAsync(SshAgentUse use, CancellationToken cancel) =>
        AskAsync(new AgentUseQuestion(use), cancel);

    /// <summary>Its end is posted behind its start, whenever it comes.</summary>
    public void WarnAgentPaused(SshAgentPause pause)
    {
        _ui.Post("session-agent-pause", () => _listener.AgentPaused(pause));
        pause.Ended.Register(() =>
            _ui.Post("session-agent-pause-end", () => _listener.AgentPauseEnded(pause))
        );
    }

    /// <summary>Tells how the host will be reached.</summary>
    internal void ShowPlan(HostPlan plan) =>
        _ui.Post("session-plan", () => _listener.Resolved(plan));

    /// <summary>Asks whether to connect without some lines of the configuration. Comes before any connection.</summary>
    internal ValueTask<bool> AllowRouteAsync(RouteDoubt doubt, CancellationToken cancel) =>
        AskAsync(new RouteQuestion(doubt), cancel);

    /// <summary>Tells what became of a tunnel.</summary>
    internal void ShowTunnel(TunnelResult tunnel) =>
        _ui.Post("session-tunnel", () => _listener.Noted(all => all.AddTunnel(tunnel)));

    public void ShowBanner(string text) => _banners.Add(text, _jumpHost);

    public void WarnReadableKeyFile(string path) =>
        _ui.Post("session-key-file", () => _listener.Noted(all => all.AddReadableKeyFile(path)));

    public void WarnHostNotRemembered(string? path) =>
        _ui.Post("session-host-not-remembered", () =>
            _listener.Noted(all => all.AddHostNotRemembered(path))
        );

    public void WarnHostKeyReplaced(SshHostCertificate certificate) =>
        _ui.Post("session-host-key-replaced", () =>
            _listener.Noted(all => all.AddReplaced(certificate, _jumpHost))
        );

    public void WarnJumpProtection(SshProtection protection)
    {
        if (_jumpHost is { } host)
        {
            _ui.Post("session-jump-protection", () =>
                _listener.Noted(all => all.AddWeakJumpHost(host, protection))
            );
        }
    }

    public void WarnRevocationIgnored(string path, int line, bool hasUnknownMarker) =>
        _ui.Post("session-revocation-ignored", () =>
            _listener.Noted(all => all.IgnoredRevocation = new(path, line, hasUnknownMarker))
        );

    private async ValueTask<T> AskAsync<T>(SessionQuestion<T> question, CancellationToken cancel)
    {
        question.JumpHost = _jumpHost;
        _ui.Post("session-question", () => _listener.Asked(question));
        try
        {
            return await question.Answered.WaitAsync(cancel);
        }
        catch (OperationCanceledException)
        {
            await question.AbandonAsync();
            throw;
        }
        finally
        {
            _ui.Post("session-question-end", () => _listener.Settled(question));
        }
    }
}
