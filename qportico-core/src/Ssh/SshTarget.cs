using System.Globalization;
using System.Net.Sockets;
using System.Text;
using QPortico.Core.Security;

namespace QPortico.Core.Ssh;

/// <summary>A host and how to log in to it.</summary>
/// <param name="Host">The host name or address.</param>
/// <param name="User">The user name on the host.</param>
/// <param name="Port">The port.</param>
public sealed record SshTarget(string Host, string User, int Port = SshTarget.DefaultPort)
{
    /// <summary>The port SSH servers listen on by default.</summary>
    public const int DefaultPort = 22;

    /// <summary>The most entries of <see cref="Variables"/>.</summary>
    public const int MostVariables = 64;

    /// <summary>The most bytes of <see cref="StartCommand"/> in UTF-8.</summary>
    public const int LongestCommand = 32_768;

    /// <summary>The ways to log in, tried in order.</summary>
    public IReadOnlyList<SshCredential> Credentials { get; init; } = [];

    /// <summary>
    /// The files with known host keys, in the OpenSSH format. A key the user trusts for good is added
    /// to the first.
    /// </summary>
    public required IReadOnlyList<string> KnownHosts { get; init; }

    /// <summary>
    /// More such files, which are only read, such as those of the whole computer. One that is missing says nothing.
    /// </summary>
    public IReadOnlyList<string> SharedKnownHosts { get; init; } = [];

    /// <summary>
    /// A text file with one public key a line. No host and no certificate authority may have one of them. The
    /// attempt ends when the file is missing or a line is damaged, because it could mean the host's key.
    /// </summary>
    public string? RevokedKeys { get; init; }

    /// <summary>
    /// The name for the host's key in the known-hosts files and for its certificate, without a port, in place of
    /// <see cref="Host"/> and <see cref="Port"/>; null for those. A key that is revoked for the real host stays so.
    /// </summary>
    public string? KeyName { get; init; }

    /// <summary>
    /// Ends the attempt with <see cref="SshFailure.HostKeyUnknown"/> where the user would otherwise be asked about
    /// the host's key.
    /// </summary>
    public bool KnownHostsOnly { get; init; }

    /// <summary>
    /// Hides the host's name in a new line of the known-hosts file. That also happens when other lines there hide
    /// theirs.
    /// </summary>
    public bool HashNames { get; init; }

    /// <summary>
    /// The only kind of address this computer connects to, for the host or its proxy; null for both kinds. Without
    /// effect behind a jump host, which has its own.
    /// </summary>
    /// <exception cref="ArgumentException">It is neither IPv4 nor IPv6.</exception>
    public AddressFamily? AddressFamily
    {
        get;
        init =>
            field = value
                is null
                    or System.Net.Sockets.AddressFamily.InterNetwork
                    or System.Net.Sockets.AddressFamily.InterNetworkV6
                ? value
                : throw new ArgumentException("Neither IPv4 nor IPv6.", nameof(value));
    }

    /// <summary>
    /// Files with certificates for the user's keys. Each is offered before the key it is for, whether a file or an
    /// agent has that. One that cannot be used is skipped.
    /// </summary>
    public IReadOnlyList<string> Certificates { get; init; } = [];

    /// <summary>The route to the host; null connects straight to it.</summary>
    public SshRoute? Route { get; init; }

    /// <summary>
    /// The least protection accepted; <see cref="KeyExchangeProtection.HybridPostQuantum"/> refuses
    /// a classical key exchange before login.
    /// </summary>
    public KeyExchangeProtection Required { get; init; } = KeyExchangeProtection.Classical;

    /// <summary>
    /// Also accepts SHA-1, CBC and RSA host keys from 1024 bits, after everything better. For one host
    /// that has nothing else; not together with a required hybrid key exchange.
    /// </summary>
    public bool AllowWeak { get; init; }

    /// <summary>
    /// The longest time to connect and log in, not counting the time the user takes to answer or the login on a jump
    /// host, which has its own.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The pause between checks that a silent host is still there; after three without an answer the
    /// connection ends. Zero sends none.
    /// </summary>
    public TimeSpan KeepAlive { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Hides the user names of this host and of its jump hosts in the log; null hides only names that can have a
    /// password in them. That of a jump host is not asked.
    /// </summary>
    public UserNameMask? LogMask { get; init; }

    /// <summary>What the tunnels of the connection allow.</summary>
    public SshTunnelLimits Tunnels { get; init; } = new();

    /// <summary>Lets the host use the user's agent; null, the default, does not.</summary>
    public SshAgentForwarding? AgentForwarding { get; init; }

    /// <summary>
    /// Set for each shell and command, after the login. The host decides which it takes, and says
    /// nothing about the others.
    /// </summary>
    /// <exception cref="ArgumentException">There are too many, or two have one name.</exception>
    public IReadOnlyList<SshVariable> Variables
    {
        get;
        init => field = Check(value);
    } = [];

    /// <summary>
    /// A command line that runs in place of the user's shell when
    /// <see cref="ISshConnection"/> opens a terminal; null for the shell.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// It is blank, too long, or has a control character other than a tab and a line end.
    /// </exception>
    public string? StartCommand
    {
        get;
        init => field = value is null ? null : Check(value);
    }

    /// <summary>
    /// The host and port, for the log and for messages of exceptions. The user name is left out, because in
    /// <c>name:password@host</c> it holds a password.
    /// </summary>
    public string Address =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(Host.Contains(':', StringComparison.Ordinal) ? $"[{Host}]" : Host)}:{Port}"
        );

    /// <summary>Returns <see cref="LogMask"/>, or a new one, with the users of this host and of its jump hosts.</summary>
    public UserNameMask MaskForLog()
    {
        var mask = LogMask ?? new UserNameMask();
        for (var host = this; host is not null; host = (host.Route as SshJump)?.Host)
        {
            mask.AddUser(host.User);
        }
        return mask;
    }

    /// <summary>
    /// Returns the user, host and port: a command can hold a secret. Show it in the window alone, and use
    /// <see cref="Address"/> for the log.
    /// </summary>
    public override string ToString() => $"{User}@{Host}:{Port}";

    private static SshVariable[] Check(IReadOnlyList<SshVariable> variables)
    {
        // A copy, so that nothing changes after the check.
        SshVariable[] all = [.. variables];
        return
            all.Length <= MostVariables
            && all.DistinctBy(variable => variable.Name).Count() == all.Length
            ? all
            : throw new ArgumentException(
                "There are too many variables, or two have one name.",
                nameof(variables)
            );
    }

    private static string Check(string command) =>
        string.IsNullOrWhiteSpace(command)
        || command.Any(each => char.IsControl(each) && each is not ('\t' or '\n'))
        || Encoding.UTF8.GetByteCount(command) > LongestCommand
            ? throw new ArgumentException(
                "The start command is blank, too long or has a control character.",
                nameof(command)
            )
            : command;
}

/// <summary>Keeps whoever reaches a tunnel from using up memory and sockets.</summary>
public sealed record SshTunnelLimits
{
    /// <summary>
    /// The most connections of a tunnel at a time, at least 1; by default as many as a browser opens
    /// in all. Each takes a socket or two and up to 2 MB of buffer. More are closed at once.
    /// </summary>
    public int Connections { get; init; } = 256;

    /// <summary>
    /// The longest time a SOCKS client takes for its request, above zero. A program sends it at
    /// once, so the default leaves room for a slow network.
    /// </summary>
    public TimeSpan Request { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>A way to log in.</summary>
public abstract record SshCredential;

/// <summary>The keys that the user's SSH agent holds.</summary>
public sealed record SshAgentCredential : SshCredential
{
    /// <summary>
    /// Where the agent listens: the full path of a socket, or a pipe of this computer. Null for the usual agent. No
    /// other agent is asked when this one does not answer.
    /// </summary>
    public string? Address { get; init; }

    /// <summary>
    /// Offers only the keys of these files and of <see cref="SshTarget.Certificates"/>; null offers all. A file can
    /// be a private key or its public one.
    /// </summary>
    public IReadOnlyList<string>? Only { get; init; }
}

/// <summary>A private key file. A missing file is skipped.</summary>
/// <param name="Path">The file. A passphrase is asked for only when the host accepts the key.</param>
public sealed record SshKeyFileCredential(string Path) : SshCredential;

/// <summary>A private key that stays elsewhere, as on a hardware key.</summary>
/// <param name="Signer">Signs with it.</param>
public sealed record SshSignerCredential(ISshSigner Signer) : SshCredential;

/// <summary>
/// The user's Kerberos ticket for the host, without a question. The realm's server learns which host it is for.
/// Without a ticket the next way has its turn. The host never gets the user's credentials.
/// </summary>
public sealed record SshKerberosCredential : SshCredential
{
    /// <summary>
    /// Uses it although <see cref="SshTarget.Route"/> is set. Say beside the setting that the host's name can then
    /// be seen on the local network: the system asks the local DNS and the realm's server about it, past the route.
    /// </summary>
    public bool AllowWithRoute { get; init; }
}

/// <summary>Whatever the host asks for, such as a one-time code; asked with its own words.</summary>
public sealed record SshInteractiveCredential : SshCredential;

/// <summary>The user's password on the host.</summary>
public sealed record SshPasswordCredential : SshCredential;

/// <summary>Signs with a private key that never leaves its owner. Called from any thread.</summary>
public interface ISshSigner
{
    /// <summary>The public key, in the encoding SSH sends.</summary>
    ReadOnlyMemory<byte> PublicKey { get; }

    /// <summary>Signs data.</summary>
    /// <param name="algorithm">The SSH signature algorithm, for example <c>rsa-sha2-512</c>.</param>
    /// <param name="data">The data, not hashed.</param>
    /// <param name="cancel">Ends the wait.</param>
    /// <returns>
    /// The signature as SSH sends it, or null when the user refused: the algorithm's name and the
    /// algorithm's own encoding of the signature, each with its length in front (RFC 4253 Sec 6.6).
    /// </returns>
    ValueTask<byte[]?> SignAsync(
        string algorithm,
        ReadOnlyMemory<byte> data,
        CancellationToken cancel
    );
}
