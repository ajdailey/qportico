namespace QPortico.Core.Ssh;

/// <summary>
/// Lets the programs on the host use the keys of the user's agent, after a question for each signature. Whoever
/// is an administrator there can ask too.
/// </summary>
public sealed record SshAgentForwarding
{
    /// <summary>
    /// The key file whose key is the only one the host sees and can use, as the agent holds it or a certificate
    /// for it. Its public key is read from the file with <c>.pub</c> behind the name; when that cannot be read,
    /// the host gets no key. Null offers all keys of the agent.
    /// </summary>
    public string? KeyFile { get; init; }
}

/// <summary>A signature the host asks the user's agent for.</summary>
/// <param name="Key">The key to sign with.</param>
/// <param name="Comment">The agent's name for the key; untrusted, and can be empty.</param>
/// <param name="Purpose">What the signature is good for.</param>
public sealed record SshAgentUse(SshKeyName Key, string Comment, SshSigningPurpose Purpose)
{
    /// <summary>The certificate for <see cref="Key"/> that is to log in; null for the plain key.</summary>
    public SshAgentCertificate? Certificate { get; init; }

    /// <summary>
    /// The keys of the hosts the agent was passed on to, in order; empty for none. Each one is a claim: the
    /// connected host names the first, or leaves it out, and whoever is an administrator of one can name any
    /// others after it. The request can come from each of them, so show all.
    /// </summary>
    public IReadOnlyList<SshKeyName> Behind { get; init; } = [];

    /// <summary>
    /// Whether the last question ended without the user's answer. This one can look nearly the same, so say that
    /// it is a new one.
    /// </summary>
    public bool IsAfterUnanswered { get; init; }
}

/// <summary>What a certificate of a user says. An authority wrote it.</summary>
/// <param name="Id">The name of the certificate; untrusted, and can be empty.</param>
/// <param name="Users">The users it is for; untrusted. Can be empty.</param>
public sealed record SshAgentCertificate(string Id, IReadOnlyList<string> Users);

/// <summary>A time in which the host gets no signature and the user no question, after refusals in a row.</summary>
/// <param name="Length">How long it lasts.</param>
/// <param name="Resume">Ends it, because the user wants to be asked again. Callable from any thread.</param>
/// <param name="Ended">Canceled when it ends: by time, by <paramref name="Resume"/> or with the connection.</param>
public sealed record SshAgentPause(TimeSpan Length, Action Resume, CancellationToken Ended);

/// <summary>A public key as the user knows it.</summary>
/// <param name="Type">The key type, for example <c>ssh-ed25519</c>.</param>
/// <param name="Fingerprint">The fingerprint as OpenSSH prints it: <c>SHA256:</c> and Base64.</param>
public sealed record SshKeyName(string Type, string Fingerprint);

/// <summary>What a signature is good for, read from the data to sign. The host wrote the data.</summary>
public abstract record SshSigningPurpose;

/// <summary>Logs a user in to an SSH host.</summary>
/// <param name="User">The user there; untrusted.</param>
/// <param name="HostKey">
/// The key of the host the login is good for; null when the data does not name it, so it can be any host.
/// </param>
public sealed record SshLoginSigning(string User, SshKeyName? HostKey) : SshSigningPurpose
{
    /// <summary>
    /// Without <see cref="HostKey"/>, the key a program on the host has named for this login. It proves nothing:
    /// the signature is good for any host, and a hostile program can name a key of its own.
    /// </summary>
    public SshKeyName? ClaimedKey { get; init; }
}

/// <summary>Signs a file, a commit or a text, as <c>ssh-keygen -Y sign</c> does.</summary>
/// <param name="Namespace">What kind of data it is, such as <c>git</c> or <c>file</c>; untrusted.</param>
public sealed record SshDataSigning(string Namespace) : SshSigningPurpose;

/// <summary>Data in no known form. The signature can be good for anything.</summary>
public sealed record SshUnknownSigning : SshSigningPurpose;
