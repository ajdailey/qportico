namespace QPortico.Core.Security;

/// <summary>How a session's key exchange holds up against a quantum computer.</summary>
public enum KeyExchangeProtection
{
    /// <summary>
    /// Classical only, or an algorithm this version does not know: a recorded session can be
    /// decrypted once a large quantum computer exists.
    /// </summary>
    Classical,

    /// <summary>A post-quantum algorithm combined with a classical one.</summary>
    HybridPostQuantum,
}
