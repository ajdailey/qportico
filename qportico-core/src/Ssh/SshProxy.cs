using System.Text;

namespace QPortico.Core.Ssh;

/// <summary>What a proxy speaks.</summary>
public enum SshProxyKind
{
    /// <summary>HTTP with the method <c>CONNECT</c>.</summary>
    Http,

    /// <summary>SOCKS version 5.</summary>
    Socks5,

    /// <summary>SOCKS version 4a, which has no password.</summary>
    Socks4a,

    /// <summary>The same as <see cref="Http"/> over TLS. The system has to accept the proxy's certificate.</summary>
    Https,
}

/// <summary>What becomes of a password for a proxy.</summary>
public enum SshProxyLogin
{
    /// <summary>The password itself goes to the proxy.</summary>
    Password,

    /// <summary>
    /// Only a digest of it does. Whoever reads the digest can try passwords on it without limit.
    /// </summary>
    Digest,

    /// <summary>
    /// Only a digest, but made with another hash than the first one of this login. Someone between the user and the
    /// proxy can cause that, to get one on which passwords are tried faster.
    /// </summary>
    OtherDigest,

    /// <summary>
    /// The password itself, although the proxy took a digest before. Someone between the user and the proxy can
    /// cause that.
    /// </summary>
    PasswordAfterDigest,

    /// <summary>
    /// The password itself, although the proxy offers a digest too: in a form the client does not have, or damaged.
    /// </summary>
    PasswordBesideDigest,
}

/// <summary>Why the system does not accept the certificate of a proxy.</summary>
public enum SshProxyCertificateProblem
{
    /// <summary>No authority the system trusts has issued it.</summary>
    UnknownAuthority,

    /// <summary>
    /// It is for another name than <see cref="SshProxy.Host"/>. A system can say this in place of
    /// <see cref="NoName"/> too, and of any further fault only that there is one.
    /// </summary>
    OtherName,

    /// <summary>It names no host in its <c>subjectAltName</c>, only elsewhere, where the name is not checked.</summary>
    NoName,

    /// <summary>It has expired, or is not valid yet.</summary>
    OutsideValidity,

    /// <summary>Another reason.</summary>
    Other,
}

/// <summary>
/// A proxy that makes the connection to the host. It learns the host's name and port, and resolves the name.
/// It holds no password, so it can be saved: <see cref="ISshQuestions.ProxyPasswordAsync"/> asks for it.
/// </summary>
public sealed record SshProxy : SshRoute
{
    /// <summary>The most bytes of the host name and of the user name in UTF-8.</summary>
    public const int LongestName = 255;

    /// <summary>Checks and creates a proxy.</summary>
    /// <param name="kind">What it speaks.</param>
    /// <param name="host">Its name or address; an IPv6 address without brackets.</param>
    /// <param name="port">Its port.</param>
    /// <param name="user">The user name on the proxy; null for a proxy without a login.</param>
    /// <exception cref="ArgumentException">A value is not allowed.</exception>
    public SshProxy(SshProxyKind kind, string host, int port, string? user = null)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentException("Not a kind of proxy.", nameof(kind));
        }
        if (!IsText(host) || !HostName.IsHost(host))
        {
            throw new ArgumentException("Not the name of a proxy.", nameof(host));
        }
        if (port is < 1 or > ushort.MaxValue)
        {
            throw new ArgumentException("Not a port.", nameof(port));
        }
        // HTTP sends the name and the password with a colon between them.
        if (
            user is not null
            && (
                !IsText(user)
                || (kind is SshProxyKind.Http or SshProxyKind.Https && user.Contains(':'))
            )
        )
        {
            throw new ArgumentException("Not a user name for this proxy.", nameof(user));
        }
        Kind = kind;
        Host = host;
        Port = port;
        User = user;
    }

    /// <summary>What it speaks.</summary>
    public SshProxyKind Kind { get; }

    /// <summary>Its name or address; an IPv6 address without brackets.</summary>
    public string Host { get; }

    /// <summary>Its port.</summary>
    public int Port { get; }

    /// <summary>The user name on the proxy, or null.</summary>
    public string? User { get; }

    /// <summary>Returns the address without the user, for example <c>socks5://proxy:1080</c>.</summary>
    public override string ToString()
    {
        var scheme = Kind switch
        {
            SshProxyKind.Http => "http",
            SshProxyKind.Https => "https",
            SshProxyKind.Socks5 => "socks5",
            _ => "socks4a",
        };
        return Host.Contains(':') ? $"{scheme}://[{Host}]:{Port}" : $"{scheme}://{Host}:{Port}";
    }

    private static bool IsText(string text) =>
        text.Length > 0
        && !text.Any(char.IsControl)
        && Encoding.UTF8.GetByteCount(text) <= LongestName;
}

/// <summary>Why a proxy does not make a connection, in its own words.</summary>
/// <param name="Code">The status of HTTP, or the reply of SOCKS.</param>
/// <param name="Text">
/// The text beside it, or the logins the proxy offers; untrusted, cleaned, and empty for SOCKS.
/// </param>
public sealed record SshProxyAnswer(int Code, string Text = "");
