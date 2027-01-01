using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// The user's questions during a login. The clock stands still while one is open, and a host that hangs up
/// ends it. An answer that comes later is cleared.
/// </summary>
/// <param name="questions">Asks the user.</param>
/// <param name="timer">The login's clock.</param>
internal sealed class LoginQuestions(ISshQuestions questions, LoginTimer timer) : ISshQuestions
{
    private bool _ended;

    /// <summary>Whether the login ends, so that no failure of a key matters any more.</summary>
    internal bool IsOver => _ended || timer.Token.IsCancellationRequested;

    /// <summary>The key files the user was warned about. One flow runs a login.</summary>
    private readonly HashSet<string> _warned = [];

    /// <summary>Watched during a question; null until the key exchange has ended.</summary>
    internal MessageLink? Link { get; set; }

    /// <summary>The login on a jump host has a clock and questions of its own.</summary>
    public ISshQuestions ForJump(SshTarget host) =>
        throw new NotSupportedException("A login asks only for its own host.");

    /// <summary>The key exchange watches the connection itself.</summary>
    public ValueTask<SshTrust> TrustHostAsync(
        SshHostKey key,
        bool hasAuthority,
        CancellationToken cancel
    ) => timer.PauseUntilAsync(stop => questions.TrustHostAsync(key, hasAuthority, stop), cancel);

    /// <inheritdoc cref="TrustHostAsync"/>
    public ValueTask<SshTrust> TrustOtherKeyAsync(
        SshHostKeyWarning warning,
        CancellationToken cancel
    ) => timer.PauseUntilAsync(stop => questions.TrustOtherKeyAsync(warning, stop), cancel);

    /// <summary>No connection is open during this question.</summary>
    public ValueTask<bool> AllowProgramAsync(SshProgram program, CancellationToken cancel) =>
        timer.PauseUntilAsync(stop => questions.AllowProgramAsync(program, stop), cancel);

    /// <summary>No connection is open during this question.</summary>
    public ValueTask<SecretText?> ProxyPasswordAsync(
        SshProxy proxy,
        SshProxyLogin login,
        int attempt,
        CancellationToken cancel
    ) =>
        timer.PauseUntilAsync(
            stop => questions.ProxyPasswordAsync(proxy, login, attempt, stop),
            cancel
        );

    public ValueTask<SecretText?> PasswordAsync(int attempt, CancellationToken cancel) =>
        AskAsync(stop => questions.PasswordAsync(attempt, stop), cancel);

    public ValueTask<SecretText?> NewPasswordAsync(
        string prompt,
        int attempt,
        CancellationToken cancel
    ) => AskAsync(stop => questions.NewPasswordAsync(prompt, attempt, stop), cancel);

    public ValueTask<IReadOnlyList<SecretText>?> AnswerAsync(
        SshInteractiveRequest request,
        CancellationToken cancel
    ) => AskAsync(stop => questions.AnswerAsync(request, stop), cancel);

    /// <summary>
    /// The key file stops the clock itself, and clears a late answer. The end of the connection becomes a
    /// cancel, because the file is not at fault and the login does not go on.
    /// </summary>
    public async ValueTask<SecretText?> PassphraseAsync(
        string path,
        IReadOnlyList<SshTarget> alsoFor,
        int attempt,
        CancellationToken cancel
    )
    {
        try
        {
            return await Open()
                .AskAsync(
                    stop =>
                        LoginTimer.AskAsync(
                            wait => questions.PassphraseAsync(path, alsoFor, attempt, wait),
                            stop
                        ),
                    cancel
                )
                .ConfigureAwait(false);
        }
        catch (IOException e)
        {
            throw new OperationCanceledException("The connection has ended.", e);
        }
    }

    /// <summary>No program of the host runs before the login ends.</summary>
    public ValueTask<bool> AllowAgentUseAsync(SshAgentUse use, CancellationToken cancel) =>
        throw new NotSupportedException("The agent is not forwarded during a login.");

    public void WarnAgentPaused(SshAgentPause pause) =>
        throw new NotSupportedException("The agent is not forwarded during a login.");

    public void ShowBanner(string text) => questions.ShowBanner(text);

    public void WarnReadableKeyFile(string path)
    {
        if (_warned.Add(path))
        {
            questions.WarnReadableKeyFile(path);
        }
    }

    public void WarnHostNotRemembered(string? path) => questions.WarnHostNotRemembered(path);

    public void WarnHostKeyReplaced(SshHostCertificate certificate) =>
        questions.WarnHostKeyReplaced(certificate);

    /// <summary>The connection behind a jump host's login tells it.</summary>
    public void WarnJumpProtection(SshProtection protection) =>
        throw new NotSupportedException("A login does not judge its own protection.");

    public void WarnRevocationIgnored(string path, int line, bool hasUnknownMarker) =>
        questions.WarnRevocationIgnored(path, line, hasUnknownMarker);

    /// <summary>
    /// Waits for a signature of another program, which can ask the user. The end of the connection becomes a
    /// cancel, because the key is not at fault and the login does not go on.
    /// </summary>
    /// <param name="sign">Must end when its token is canceled.</param>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    internal Task<byte[]?> SignAsync(Func<CancellationToken, Task<byte[]?>> sign) =>
        WaitAsync(sign, timer.Token);

    /// <summary>
    /// The same for any work whose time does not depend on the host. A result that comes too late is disposed.
    /// </summary>
    /// <param name="work">Does it. The wait also ends when it ignores its token.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <exception cref="OperationCanceledException">The login ends, or the wait does.</exception>
    internal async Task<T> WaitAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancel
    )
    {
        IOException? own = null;
        try
        {
            return await AskAsync(
                    async stop =>
                    {
                        try
                        {
                            return await work(stop).ConfigureAwait(false);
                        }
                        catch (IOException e)
                        {
                            own = e;
                            throw;
                        }
                    },
                    cancel
                )
                .ConfigureAwait(false);
        }
        catch (IOException e) when (e != own)
        {
            _ended = true;
            throw new OperationCanceledException("The connection has ended.", e);
        }
    }

    private async ValueTask<T> AskAsync<T>(
        Func<CancellationToken, ValueTask<T>> ask,
        CancellationToken cancel
    ) =>
        await Open()
            .AskAsync(stop => timer.PauseUntilAsync(ask, stop), cancel)
            .ConfigureAwait(false);

    private MessageLink Open() =>
        Link ?? throw new InvalidOperationException("A login question came before the login.");
}
