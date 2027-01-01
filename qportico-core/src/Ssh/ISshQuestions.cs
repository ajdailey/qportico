using QPortico.Core.Security;

namespace QPortico.Core.Ssh;

/// <summary>
/// What only the user can answer during a login, and later for the keys of the agent. Called from a worker
/// thread; null or <see cref="SshTrust.No"/> ends the attempt or moves on to the next credential. Texts from the
/// host are untrusted. Whoever asks disposes the secrets it gets, at once after their use.
/// </summary>
public interface ISshQuestions
{
    /// <summary>
    /// Returns the questions of a jump host on the route to the destination. Each one names the jump host and says that
    /// it is one, so that nobody types the password of one host for the other. Called from a worker thread, on the
    /// questions of the host behind it.
    /// </summary>
    /// <param name="host">The jump host.</param>
    ISshQuestions ForJump(SshTarget host);

    /// <summary>Asks whether to trust a host seen for the first time.</summary>
    /// <param name="key">The host's key.</param>
    /// <param name="hasAuthority">
    /// Whether a certificate authority is known for every host and did not vouch for this one. The host need not
    /// be a new one then: certificates leave no line in the known-hosts file.
    /// </param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    /// <returns>Whether to trust it, and for how long.</returns>
    ValueTask<SshTrust> TrustHostAsync(SshHostKey key, bool hasAuthority, CancellationToken cancel);

    /// <summary>
    /// Asks whether to trust a key where another one was expected: a rebuilt host, or someone in the
    /// middle. Show it as a strong warning, not as the question for a new host.
    /// </summary>
    /// <param name="warning">The key shown and what was expected.</param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    /// <returns>
    /// Whether to trust it, and for how long. A remembered key goes beside the known ones.
    /// </returns>
    ValueTask<SshTrust> TrustOtherKeyAsync(SshHostKeyWarning warning, CancellationToken cancel);

    /// <summary>
    /// Asks whether to start a program that connects to the host. Called before the first start of an attempt. Show
    /// the program with its arguments, its line and where that stands, all of it untrusted, and what it runs for.
    /// </summary>
    /// <param name="program">The program.</param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    /// <returns>Whether to start it.</returns>
    ValueTask<bool> AllowProgramAsync(SshProgram program, CancellationToken cancel);

    /// <summary>
    /// Asks for the user's password on a proxy, before there is a connection to the host. Name the proxy, so
    /// that nobody types the password of the host. Say what the proxy gets, and that others can read it unless the
    /// proxy is one of <see cref="SshProxyKind.Https"/>.
    /// </summary>
    /// <param name="proxy">The proxy.</param>
    /// <param name="login">What goes to it.</param>
    /// <param name="attempt">1, then higher after a wrong password.</param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    /// <returns>The password; null ends the attempt.</returns>
    ValueTask<SecretText?> ProxyPasswordAsync(
        SshProxy proxy,
        SshProxyLogin login,
        int attempt,
        CancellationToken cancel
    );

    /// <summary>Asks for the user's password on the host.</summary>
    /// <param name="attempt">1, then higher after a wrong password.</param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    ValueTask<SecretText?> PasswordAsync(int attempt, CancellationToken cancel);

    /// <summary>Asks for a new password, because the host demands one. Null ends this way to log in.</summary>
    /// <param name="prompt">The host's text; untrusted, and can be empty.</param>
    /// <param name="attempt">1, then higher after the host refused the new password.</param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    ValueTask<SecretText?> NewPasswordAsync(string prompt, int attempt, CancellationToken cancel);

    /// <summary>
    /// Asks for the passphrase of a key file. Say to which other hosts the unlocked key also logs in: the user
    /// agrees to that with the same answer.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="alsoFor">
    /// The hosts behind this one that use the file too, in the order of the way. They ask no more once the
    /// passphrase was right.
    /// </param>
    /// <param name="attempt">1, then higher after a wrong passphrase.</param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    ValueTask<SecretText?> PassphraseAsync(
        string path,
        IReadOnlyList<SshTarget> alsoFor,
        int attempt,
        CancellationToken cancel
    );

    /// <summary>Asks what the host wants to know.</summary>
    /// <param name="request">The host's questions; there can be none, only a text to show.</param>
    /// <param name="cancel">Canceled when the answer is no longer needed.</param>
    /// <returns>One answer for each question, in order.</returns>
    ValueTask<IReadOnlyList<SecretText>?> AnswerAsync(
        SshInteractiveRequest request,
        CancellationToken cancel
    );

    /// <summary>
    /// Asks whether the user's agent may sign for the host, once. Called at any time while the connection is open,
    /// one question at a time for a connection. The user can be typing then: no typed key may allow it. Name the
    /// host whose connection asks.
    /// </summary>
    /// <param name="use">The key, and what the signature is good for.</param>
    /// <param name="cancel">Canceled after 2 minutes, or when the host asks no more.</param>
    /// <returns>Whether to sign.</returns>
    ValueTask<bool> AllowAgentUseAsync(SshAgentUse use, CancellationToken cancel);

    /// <summary>
    /// Tells that no question about the agent comes for a while. Called once for each pause, from a worker thread,
    /// and must return at once. Show it until <see cref="SshAgentPause.Ended"/>.
    /// </summary>
    /// <param name="pause">The pause.</param>
    void WarnAgentPaused(SshAgentPause pause);

    /// <summary>Shows a text the host sends before the login, such as a legal notice. Called from a worker thread, and must return at once.</summary>
    /// <param name="text">The text; untrusted, and at most 16,384 characters.</param>
    void ShowBanner(string text);

    /// <summary>
    /// Warns that other accounts of this computer can read a private key file. The login goes on and uses it.
    /// Called at most once a login for each file, from a worker thread, and must return at once.
    /// </summary>
    /// <param name="path">The file, as the credential names it.</param>
    void WarnReadableKeyFile(string path);

    /// <summary>
    /// Warns that a host key the user trusted for good could not be written to the known-hosts file, so the
    /// next connection asks again. The login goes on. Called at most once a login, from a worker thread, and
    /// must return at once.
    /// </summary>
    /// <param name="path">The file; null when the target names none.</param>
    void WarnHostNotRemembered(string? path);

    /// <summary>
    /// Warns that the host's key is not the known one any more, and that a certificate vouches for the new one.
    /// The login goes on. The known-hosts file still has the old key, so every connection takes this way. Called
    /// at most once a login, from a worker thread, and must return at once.
    /// </summary>
    /// <param name="certificate">The certificate, with the authority.</param>
    void WarnHostKeyReplaced(SshHostCertificate certificate);

    /// <summary>
    /// Warns that the connection to a jump host has a classical key exchange or weak algorithms: the login there and
    /// the names of the hosts behind it depend on it. Called on the questions of that jump host, once, after the
    /// login there, from a worker thread, and must return at once. The destination's protection is
    /// <see cref="ISshConnection.Protection"/>.
    /// </summary>
    /// <param name="protection">What protects the connection to the jump host.</param>
    void WarnJumpProtection(SshProtection protection);

    /// <summary>
    /// Warns that a line has no effect although it can be meant to revoke a key: the key is of an unknown type, or
    /// the line has an unknown marker, whatever host it names. Called at most once a login, for the first such line,
    /// from a worker thread, and must return at once.
    /// </summary>
    /// <param name="path">The known-hosts file.</param>
    /// <param name="line">The number of the line.</param>
    /// <param name="hasUnknownMarker">Whether the marker is what is unknown.</param>
    void WarnRevocationIgnored(string path, int line, bool hasUnknownMarker);
}

/// <summary>A host's public key.</summary>
/// <param name="Host">The host, as the user named it.</param>
/// <param name="Port">The port.</param>
/// <param name="Type">The key type, for example <c>ssh-ed25519</c>.</param>
/// <param name="Fingerprint">The fingerprint as OpenSSH prints it: <c>SHA256:</c> and Base64.</param>
public sealed record SshHostKey(string Host, int Port, string Type, string Fingerprint)
{
    /// <summary>The name the key was looked up by, <see cref="SshTarget.KeyName"/>; null for the host's own.</summary>
    public string? KeyName { get; init; }
}

/// <summary>Questions a host asks during a login.</summary>
/// <param name="Title">The title; often empty.</param>
/// <param name="Instruction">A text to show; often empty.</param>
/// <param name="Questions">The questions.</param>
public sealed record SshInteractiveRequest(
    string Title,
    string Instruction,
    IReadOnlyList<SshInteractiveQuestion> Questions
);

/// <summary>One question.</summary>
/// <param name="Text">The question.</param>
/// <param name="Secret">True when the answer must not show as it is typed.</param>
public sealed record SshInteractiveQuestion(string Text, bool Secret);
