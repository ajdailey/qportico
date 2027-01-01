namespace QPortico.Ssh.Client.Proxy;

/// <summary>How a proxy takes a request.</summary>
internal enum ProxyResult
{
    /// <summary>From here on the stream is the host's.</summary>
    Connected,

    /// <summary>It wants a password, or another one than it got.</summary>
    WantsPassword,

    /// <summary>It takes only logins the client does not have.</summary>
    WantsOtherLogin,

    /// <summary>It does not connect to the host.</summary>
    Refused,
}

/// <summary>The answer of a proxy. Only after <see cref="ProxyResult.Connected"/> the stream is of use.</summary>
/// <param name="Result">How it takes the request.</param>
/// <param name="Code">The status of HTTP, or the reply of SOCKS.</param>
/// <param name="Text">The text beside it, or the logins it offers; cleaned.</param>
/// <param name="Digest">
/// For <see cref="ProxyResult.WantsPassword"/>: the login with a digest of it; null when it takes only the
/// password itself.
/// </param>
/// <param name="HasUnusableDigest">
/// Whether it offers a digest that the client cannot use, and the password itself.
/// </param>
/// <param name="HasDamagedInfo">
/// For <see cref="ProxyResult.Connected"/>: whether a line about the login is damaged and names no proof.
/// </param>
internal sealed record ProxyReply(
    ProxyResult Result,
    int Code = 0,
    string Text = "",
    DigestChallenge? Digest = null,
    bool HasUnusableDigest = false,
    bool HasDamagedInfo = false
);
