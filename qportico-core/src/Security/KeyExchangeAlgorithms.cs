using System.Collections.Frozen;

namespace QPortico.Core.Security;

/// <summary>Classifies SSH key exchange algorithm names.</summary>
public static class KeyExchangeAlgorithms
{
    private static readonly FrozenSet<string> _hybrid = new[]
    {
        "mlkem768x25519-sha256",
        "mlkem768nistp256-sha256",
        "mlkem1024nistp384-sha384",
        "sntrup761x25519-sha512",
        "sntrup761x25519-sha512@openssh.com",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Returns the protection a negotiated algorithm gives. An unknown name is
    /// <see cref="KeyExchangeProtection.Classical"/>, so it warns instead of claiming protection.
    /// </summary>
    /// <param name="name">The algorithm name as negotiated.</param>
    public static KeyExchangeProtection Classify(string name) =>
        _hybrid.Contains(name)
            ? KeyExchangeProtection.HybridPostQuantum
            : KeyExchangeProtection.Classical;
}
