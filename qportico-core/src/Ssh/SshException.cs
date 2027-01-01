using QPortico.Core.Terminal;

namespace QPortico.Core.Ssh;

/// <summary>
/// An SSH operation failed. The properties are for the user, whose text the application writes. The
/// message is for the log only. Whoever handles the exception logs it; the SSH module does not.
/// </summary>
/// <param name="failure">Why.</param>
/// <param name="detail">
/// The message: more about it, in English and without a secret. It can hold text from the host.
/// </param>
/// <param name="cause">The exception behind it.</param>
public sealed class SshException(SshFailure failure, string detail, Exception? cause = null)
    : IOException(detail, cause)
{
    /// <summary>Why it failed.</summary>
    public SshFailure Failure { get; } = failure;

    /// <summary>
    /// The key the host showed, for <see cref="SshFailure.HostKeyChanged"/>,
    /// <see cref="SshFailure.HostKeyRevoked"/>, <see cref="SshFailure.HostKeyUnknown"/> and
    /// <see cref="SshFailure.HostNotTrusted"/>.
    /// </summary>
    public SshHostKey? HostKey { get; init; }

    /// <summary>
    /// The certificate authority that is marked as revoked, for <see cref="SshFailure.HostKeyRevoked"/>; null
    /// when the host's own key is.
    /// </summary>
    public SshHostKey? RevokedAuthority { get; init; }

    /// <summary>
    /// For <see cref="SshFailure.HostKeyChanged"/>, whether a certificate authority is known for the host that did
    /// not vouch for the new key.
    /// </summary>
    public bool HasAuthority { get; init; }

    /// <summary>
    /// The file, for <see cref="SshFailure.KnownHostsUnreadable"/> and <see cref="SshFailure.RevokedKeysUnreadable"/>.
    /// </summary>
    public string? FilePath { get; init; }

    /// <summary>The time allowed, for <see cref="SshFailure.TimedOut"/>.</summary>
    public TimeSpan? Limit { get; init; }

    /// <summary>
    /// The version line of the host, for <see cref="SshFailure.UnsupportedVersion"/>; untrusted
    /// text.
    /// </summary>
    public string? HostVersion { get; init; }

    /// <summary>
    /// What the two sides do not share, for <see cref="SshFailure.NoCommonAlgorithm"/>,
    /// <see cref="SshFailure.ProtectionTooWeak"/> and some <see cref="SshFailure.LoginRefused"/>.
    /// </summary>
    public SshMismatch? Mismatch { get; init; }

    /// <summary>
    /// The proxy, for every failure whose name starts with it, and for <see cref="SshFailure.TimedOut"/> when the
    /// proxy had not answered.
    /// </summary>
    public SshProxy? Proxy { get; init; }

    /// <summary>
    /// What the proxy answered, for <see cref="SshFailure.ProxyRefused"/> and
    /// <see cref="SshFailure.ProxyLoginUnsupported"/>; null when it closed the connection without an answer.
    /// </summary>
    public SshProxyAnswer? ProxyAnswer { get; init; }

    /// <summary>
    /// What is wrong with the proxy's certificate, for <see cref="SshFailure.ProxyCertificateRefused"/>.
    /// </summary>
    public IReadOnlyList<SshProxyCertificateProblem>? ProxyCertificate { get; init; }

    /// <summary>
    /// The most bytes of a password in UTF-8, for <see cref="SshFailure.ProxyPasswordUnusable"/>.
    /// </summary>
    public int? LongestPassword { get; init; }

    /// <summary>
    /// How the <see cref="SshProgram"/> ended, for <see cref="SshFailure.ProgramEnded"/>; null when the system does not
    /// say.
    /// </summary>
    public ProgramExit? ProgramExit { get; init; }

    /// <summary>
    /// The end of what the <see cref="SshProgram"/> wrote as errors, at most 2,000 characters; untrusted text. It can
    /// be there for every failure of a host behind one.
    /// </summary>
    public string? ProgramErrors { get; init; }

    /// <summary>
    /// For <see cref="SshFailure.LoginRefused"/>, whether Kerberos was left out because of the route, see
    /// <see cref="SshKerberosCredential.AllowWithRoute"/>.
    /// </summary>
    public bool HasSkippedKerberos { get; init; }

    /// <summary>
    /// The jump host at which it failed; null for the destination itself. Every other property is about this host
    /// then. <see cref="SshFailure.RequestRefused"/> means that it did not connect to the next host. For
    /// <see cref="SshFailure.JumpLoop"/>, the host that is on the way twice; null when there are too many.
    /// </summary>
    public SshTarget? JumpHost { get; init; }

    /// <summary>
    /// Returns an equal exception for another caller: a shared one would mix their stack traces.
    /// </summary>
    public SshException Copy() => With(Message, JumpHost, ProgramErrors);

    /// <summary>Returns an equal exception with the errors of the program.</summary>
    /// <param name="errors">See <see cref="ProgramErrors"/>.</param>
    public SshException WithProgramErrors(string errors) => With(Message, JumpHost, errors);

    /// <summary>Returns an equal exception that names a jump host, unless this one names another already.</summary>
    /// <param name="host">The jump host at which it failed.</param>
    public SshException At(SshTarget host) =>
        JumpHost is null
            ? With($"The jump host {host.Address}: {Message}", host, ProgramErrors)
            : Copy();

    private SshException With(string message, SshTarget? jumpHost, string? errors) =>
        new(Failure, message, InnerException)
        {
            HostKey = HostKey,
            RevokedAuthority = RevokedAuthority,
            HasAuthority = HasAuthority,
            FilePath = FilePath,
            Limit = Limit,
            HostVersion = HostVersion,
            Mismatch = Mismatch,
            Proxy = Proxy,
            ProxyAnswer = ProxyAnswer,
            ProxyCertificate = ProxyCertificate,
            LongestPassword = LongestPassword,
            ProgramExit = ProgramExit,
            ProgramErrors = errors,
            HasSkippedKerberos = HasSkippedKerberos,
            JumpHost = jumpHost,
        };
}

/// <summary>What the two sides do not share. Someone in the middle can cause it.</summary>
/// <param name="Kind">What has no match.</param>
/// <param name="Offered">What the host offers for it; untrusted, cleaned, at most 32.</param>
/// <param name="WeakWouldHelp">
/// True when <see cref="SshTarget.AllowWeak"/> would give a match.
/// </param>
public sealed record SshMismatch(
    SshAlgorithmKind Kind,
    IReadOnlyList<string> Offered,
    bool WeakWouldHelp
);

/// <summary>Why an SSH operation failed.</summary>
public enum SshFailure
{
    /// <summary>The host name has no address, or nothing answered there.</summary>
    Unreachable,

    /// <summary>There is no connection to the proxy.</summary>
    ProxyUnreachable,

    /// <summary>The proxy did not connect to the host.</summary>
    ProxyRefused,

    /// <summary>The proxy's answer cannot be read: most likely it is of another kind, or no proxy.</summary>
    ProxyNotUnderstood,

    /// <summary>The system does not accept the certificate of the proxy. No password was sent to it.</summary>
    ProxyCertificateRefused,

    /// <summary>
    /// The proxy wants a login, and no password was accepted or given. Without a
    /// <see cref="SshProxy.User"/> nobody was asked.
    /// </summary>
    ProxyLoginRefused,

    /// <summary>
    /// The password of the user is too long for the proxy, or empty where it allows none. It was not sent.
    /// </summary>
    ProxyPasswordUnusable,

    /// <summary>
    /// The proxy accepted a digest of the password, and its proof that it knows the password is wrong: it can be a
    /// false one.
    /// </summary>
    ProxyNotProven,

    /// <summary>The proxy takes only logins the client does not have, such as NTLM.</summary>
    ProxyLoginUnsupported,

    /// <summary>
    /// The route to the host has the same host twice, or more than <see cref="SshJump.MostHosts"/>. Nothing
    /// was connected.
    /// </summary>
    JumpLoop,

    /// <summary>The user did not allow the <see cref="SshProgram"/>. It was not started.</summary>
    ProgramNotAllowed,

    /// <summary>The system did not start the <see cref="SshProgram"/>.</summary>
    ProgramNotStarted,

    /// <summary>The <see cref="SshProgram"/> ended by itself, and the connection with it.</summary>
    ProgramEnded,

    /// <summary>The time ran out.</summary>
    TimedOut,

    /// <summary>The user did not trust the host's key.</summary>
    HostNotTrusted,

    /// <summary>
    /// The host's key is not known, and <see cref="SshTarget.KnownHostsOnly"/> allows no question about it.
    /// </summary>
    HostKeyUnknown,

    /// <summary>The host's key is not the known one.</summary>
    HostKeyChanged,

    /// <summary>The host's key, or the authority of its certificate, is marked as revoked.</summary>
    HostKeyRevoked,

    /// <summary>
    /// A known-hosts file exists and cannot be read, or a line in it that revokes a key is damaged.
    /// It can hold another key for the host or mark this one as revoked, so the host's key was not
    /// judged.
    /// </summary>
    KnownHostsUnreadable,

    /// <summary>
    /// <see cref="SshTarget.RevokedKeys"/> is missing, cannot be read or has a line that is no public key, so the
    /// host's key was not judged.
    /// </summary>
    RevokedKeysUnreadable,

    /// <summary>The host speaks no version of SSH the client does.</summary>
    UnsupportedVersion,

    /// <summary>The two sides share no key exchange, cipher or host key algorithm.</summary>
    NoCommonAlgorithm,

    /// <summary>The key exchange gives less protection than required.</summary>
    ProtectionTooWeak,

    /// <summary>No credential was accepted.</summary>
    LoginRefused,

    /// <summary>The host refused a shell, a command or a tunnel.</summary>
    RequestRefused,

    /// <summary>The local address of a tunnel cannot be used.</summary>
    AddressUnavailable,

    /// <summary>The connection ended.</summary>
    ConnectionLost,

    /// <summary>The host broke the protocol, or something unexpected failed.</summary>
    Other,
}
