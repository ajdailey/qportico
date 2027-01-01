using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Login;

/// <summary>A public key to ask the host about.</summary>
/// <param name="Type">The SSH name of its type; for a certificate that of the key in it.</param>
/// <param name="Blob">The key or certificate, as the host gets it.</param>
/// <param name="IsCertificate">Whether it is a certificate.</param>
internal sealed record OfferedKey(
    string Type,
    ReadOnlyMemory<byte> Blob,
    bool IsCertificate = false
)
{
    internal OfferedKey(PublicKey key)
        : this(key.Type, key.Blob) { }

    internal OfferedKey(Certificate certificate)
        : this(certificate.KeyType, certificate.Blob, IsCertificate: true) { }

    /// <summary>What a request names for a signature algorithm. The signature has the plain name.</summary>
    internal string NameFor(string algorithm) =>
        IsCertificate ? Certificate.NameFor(algorithm) : algorithm;
}

/// <summary>Keys of one credential, offered one after another.</summary>
internal interface IKeySource
{
    /// <summary>Returns the next key, or null when there is none left. It ends the use of the last one.</summary>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    Task<OfferedKey?> OfferAsync();

    /// <summary>
    /// Signs with the key offered last, which the host accepts. Callable more than once, with another
    /// algorithm.
    /// </summary>
    /// <returns>A signature that is right; null when there is none, with a line in the log.</returns>
    /// <exception cref="OperationCanceledException">The login ends.</exception>
    Task<byte[]?> SignAsync(string algorithm, ReadOnlyMemory<byte> data);

    /// <summary>
    /// The key offered last is not needed any more; a private one is cleared. Call it for each key.
    /// </summary>
    /// <param name="refused">Whether the host does not take it, or need not be asked.</param>
    void Release(bool refused);

    /// <summary>
    /// Another method has its turn, and can wait for the user. A private key in memory is cleared.
    /// </summary>
    /// <returns>Whether one was: the keys then start anew, with the first one.</returns>
    bool Rest();
}
