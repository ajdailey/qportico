using System.Formats.Asn1;
using System.Security.Cryptography;
using QPortico.Core.Concurrency;
using QPortico.Ssh.Client.Crypto;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Keys;

/// <summary>
/// An encrypted private key, as its file has it. Its encryption is known and its work is within
/// <see cref="DerivationLimits"/>, so only the passphrase is missing. It holds no secret, and can be used
/// more than once and from any thread.
/// </summary>
internal abstract class LockedKey
{
    /// <summary>The public key the file shows in the clear; null when it shows none.</summary>
    internal virtual PublicKey? PublicKey => null;

    /// <summary>Whether the file can hold the private half of a key, as far as it shows.</summary>
    internal virtual bool CanBe(PublicKey key) => true;

    /// <summary>Decrypts the key. Can take seconds, so it runs on a worker.</summary>
    /// <param name="passphrase">The passphrase in UTF-8; the caller disposes it.</param>
    /// <param name="workers">Can help with the work; null for no help.</param>
    /// <param name="cancel">
    /// Ends the work, unless that is too short for it. When the call returns or throws, nothing reads the passphrase.
    /// </param>
    /// <returns>The key, which fits <see cref="PublicKey"/>; the caller disposes it.</returns>
    /// <exception cref="WrongPassphraseException">The passphrase does not fit.</exception>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    /// <exception cref="NotSupportedException">The key is of a type or size we do not use.</exception>
    internal PrivateKey Unlock(Secret passphrase, Workers? workers, CancellationToken cancel) =>
        KeyReader.Guard(() => Open(passphrase, workers, cancel));

    protected abstract PrivateKey Open(
        Secret passphrase,
        Workers? workers,
        CancellationToken cancel
    );
}

/// <summary>The passphrase does not fit, or the encrypted data was changed: the two look the same.</summary>
/// <remarks>It has no cause: that of a parser would tell what the decrypted data holds.</remarks>
internal sealed class WrongPassphraseException()
    : CryptographicException("The passphrase is wrong.");

/// <summary>What a key file holds: exactly one of the two.</summary>
/// <param name="Open">A key without a passphrase; whoever reads the file disposes it.</param>
/// <param name="Locked">A key that needs one.</param>
internal readonly record struct KeyContent(PrivateKey? Open, LockedKey? Locked);

/// <summary>Reads the text of a key file in any of the formats.</summary>
internal static class KeyReader
{
    /// <summary>
    /// Reads a key, or prepares it for its passphrase. What no passphrase would make usable is refused
    /// here.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is damaged.</exception>
    /// <exception cref="NotSupportedException">
    /// The format, the type or the encryption is unknown, or it asks for too much work.
    /// </exception>
    internal static KeyContent Read(KeyText text) =>
        Guard(() =>
            text.Label switch
            {
                OpenSshKey.Label => OpenSshKey.Read(text),
                PpkKey.Label => PpkKey.Read(text),
                _ => PemKey.Read(text),
            }
        );

    /// <summary>
    /// Turns the failures of our parsers into those a key file can have, each with a fixed text and without its
    /// cause. A parser names a length or a name it has read, which can be four bytes of the private key: a
    /// changed file moves the place it reads from. The log has the text of every failure.
    /// </summary>
    internal static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (ShortKeyException)
        {
            throw new NotSupportedException(
                $"Its RSA key is too short; the least is {PublicKey.LeastRsaBits} bits."
            );
        }
        catch (UnknownKeyTypeException)
        {
            throw new NotSupportedException("Its key type is not supported.");
        }
        catch (Exception e) when (e is ProtocolException or AsnContentException)
        {
            throw new InvalidDataException("Its data is damaged.");
        }
    }
}
