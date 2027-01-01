using QPortico.Core.Security;

namespace QPortico.Core.Ssh;

/// <summary>What protects a connection.</summary>
/// <param name="KeyExchange">The negotiated key exchange algorithm.</param>
/// <param name="Cipher">The negotiated cipher from the host.</param>
/// <param name="HostKey">The key the host proved it holds.</param>
public sealed record SshProtection(string KeyExchange, string Cipher, SshHostKey HostKey)
{
    /// <summary>How the key exchange holds up against a quantum computer.</summary>
    public KeyExchangeProtection Level => KeyExchangeAlgorithms.Classify(KeyExchange);

    /// <summary>The weak algorithms in use; empty when there are none. Show it while connected.</summary>
    public IReadOnlyList<SshWeakness> Weak { get; init; } = [];

    /// <summary>The certificate that vouches for the host key; null when none did.</summary>
    public SshHostCertificate? Certificate { get; init; }
}

/// <summary>A valid host certificate.</summary>
/// <param name="Id">The name the authority gave it; untrusted, cleaned, at most 1,024 characters.</param>
/// <param name="AuthorityType">The type of the authority's key.</param>
/// <param name="AuthorityFingerprint">The fingerprint of the authority's key.</param>
/// <param name="ValidUntil">The end of its validity; null when it has none.</param>
public sealed record SshHostCertificate(
    string Id,
    string AuthorityType,
    string AuthorityFingerprint,
    DateTimeOffset? ValidUntil
);

/// <summary>A weak algorithm in use.</summary>
/// <param name="Kind">What it is used for.</param>
/// <param name="Name">
/// Its SSH name, or the size in bits for <see cref="SshAlgorithmKind.HostKeySize"/>.
/// </param>
public sealed record SshWeakness(SshAlgorithmKind Kind, string Name);

/// <summary>What an algorithm is used for.</summary>
public enum SshAlgorithmKind
{
    /// <summary>The key exchange.</summary>
    KeyExchange,

    /// <summary>The host's signature.</summary>
    HostKey,

    /// <summary>The size of the host's RSA key.</summary>
    HostKeySize,

    /// <summary>The cipher of either direction.</summary>
    Cipher,

    /// <summary>The MAC of either direction.</summary>
    Mac,

    /// <summary>The signature of a login with a key.</summary>
    LoginSignature,
}
