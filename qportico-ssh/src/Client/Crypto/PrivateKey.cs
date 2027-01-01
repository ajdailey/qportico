using System.Security.Cryptography;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// A private key that can sign. One that exists fits its <see cref="PublicKey"/>, which is computed from
/// it. Disposing it clears its numbers.
/// </summary>
internal abstract class PrivateKey(PublicKey publicKey) : IDisposable
{
    internal PublicKey PublicKey { get; } = publicKey;

    /// <summary>Signs data.</summary>
    /// <param name="algorithm">
    /// The algorithm's SSH name: the key type, or <c>rsa-sha2-256</c> or <c>rsa-sha2-512</c> for RSA, whose
    /// key type means SHA-1. The caller asks for that only where the user allows it.
    /// </param>
    /// <param name="data">What to sign.</param>
    /// <returns>The signature in its SSH encoding, with the algorithm's name.</returns>
    /// <exception cref="ArgumentException">The key cannot sign with the algorithm.</exception>
    /// <exception cref="CryptographicException">The system failed, or the signature is wrong. Nothing may be sent.</exception>
    /// <exception cref="ObjectDisposedException">The key was cleared.</exception>
    internal byte[] Sign(string algorithm, ReadOnlySpan<byte> data)
    {
        var value = SignValue(algorithm, data);
        var writer = new WireWriter(new byte[WireLimits.Signature]);
        writer.Text(algorithm);
        writer.String(value);
        try
        {
            // One wrong signature can give the private key away. An RSA key checks one over SHA-1 itself,
            // as that check here has a limit for the size of a key.
            if (algorithm != PublicKey.RsaType)
            {
                Signatures.Verify(PublicKey, algorithm, data, writer.Written);
            }
        }
        catch (ProtocolException)
        {
            throw new CryptographicException("The system made a wrong signature.");
        }
        return writer.Written.ToArray();
    }

    public abstract void Dispose();

    /// <summary>Returns what follows the algorithm's name.</summary>
    protected abstract byte[] SignValue(string algorithm, ReadOnlySpan<byte> data);

    protected ArgumentException Unknown(string algorithm) =>
        new($"A key of the type {PublicKey.Type} cannot sign with {algorithm}.", nameof(algorithm));
}
