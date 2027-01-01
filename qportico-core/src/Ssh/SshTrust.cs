namespace QPortico.Core.Ssh;

/// <summary>The user's answer about a host's key. Every other value counts as <see cref="No"/>.</summary>
public enum SshTrust
{
    /// <summary>Do not connect.</summary>
    No,

    /// <summary>Trust the key for this connection only; nothing is written.</summary>
    Once,

    /// <summary>Trust the key and remember it.</summary>
    Always,
}

/// <summary>A host shows a key where another one was expected.</summary>
/// <param name="Shown">The key it shows.</param>
/// <param name="Known">
/// The keys known for this host, all of other types and at most 32; can be empty.
/// </param>
/// <param name="Certificate">
/// Why no certificate vouches for the key; null when none is expected.
/// </param>
public sealed record SshHostKeyWarning(
    SshHostKey Shown,
    IReadOnlyList<SshHostKey> Known,
    SshCertificateProblem? Certificate
)
{
    /// <summary>Whether a line about this host has a key or an authority that cannot be read.</summary>
    public bool HasUnreadable { get; init; }
}

/// <summary>Why a host has no valid certificate although an authority is known for it.</summary>
public enum SshCertificateProblem
{
    /// <summary>The host shows a plain key.</summary>
    Missing,

    /// <summary>Another authority signed it, or one whose key or signature type is refused.</summary>
    UnknownAuthority,

    /// <summary>It is for other host names.</summary>
    OtherName,

    /// <summary>The time here is before or after its validity; the clock can also be wrong.</summary>
    OutsideValidity,

    /// <summary>It has a condition this program does not support.</summary>
    UnsupportedCondition,

    /// <summary>
    /// The authority is known for the host on another port only, so it does not count for this one. Whether the
    /// host has a certificate is not known.
    /// </summary>
    OtherPort,
}
