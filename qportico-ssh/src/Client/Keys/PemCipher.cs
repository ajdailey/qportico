using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Client.Keys;

/// <summary>The ciphers of encrypted PEM files. All but RC4 are block ciphers in CBC mode.</summary>
internal enum PemEngine
{
    Aes,
    TripleDes,
    Des,
    Rc2,
    Rc4,
}

/// <summary>
/// Decrypts a PEM file. .NET does AES and 3DES. DES, RC2 and RC4 are BouncyCastle's, because a Linux system can
/// lack them; it keeps copies of their keys that nothing clears.
/// </summary>
/// <param name="Engine">The cipher.</param>
/// <param name="KeySize">The bytes of its key.</param>
internal sealed record PemCipher(PemEngine Engine, int KeySize)
{
    /// <summary>The bytes of a block and of the vector; 0 for a stream cipher.</summary>
    internal int BlockSize { get; } =
        Engine switch
        {
            PemEngine.Aes => 16,
            PemEngine.Rc4 => 0,
            _ => 8,
        };

    /// <summary>Whether encrypted data can have this length. A file cut in the middle shows here.</summary>
    internal bool Takes(int length) => length > 0 && length % Math.Max(BlockSize, 1) == 0;

    /// <summary>Decrypts the data into a buffer of ours, removes the padding and hands over the rest.</summary>
    /// <param name="key">The key.</param>
    /// <param name="vector">The vector.</param>
    /// <param name="data">What to decrypt, of a length that <see cref="Takes"/> allows.</param>
    /// <param name="read">Gets the decrypted data, which is cleared afterwards.</param>
    /// <exception cref="WrongPassphraseException">The padding does not fit.</exception>
    internal T Read<T>(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> vector,
        byte[] data,
        Func<ReadOnlyMemory<byte>, T> read
    )
    {
        using var plain = new Secret(data);
        switch (Engine)
        {
            case PemEngine.Aes:
                CbcDecryption.Aes(key, vector, plain.Span);
                break;
            case PemEngine.TripleDes:
                CbcDecryption.TripleDes(key, vector, plain.Span);
                break;
            case PemEngine.Rc4:
                var stream = new RC4Engine();
                stream.Init(false, new KeyParameter(key));
                stream.ProcessBytes(data, plain.Span);
                break;
            default:
                DecryptWithLibrary(key, vector, data, plain.Span);
                break;
        }
        var length =
            BlockSize == 0
                ? plain.Length
                : CbcDecryption.LengthWithoutPadding(plain.Span, BlockSize)
                    ?? throw new WrongPassphraseException();
        return read(plain.Array.AsMemory(0, length));
    }

    private void DecryptWithLibrary(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> vector,
        ReadOnlySpan<byte> data,
        Span<byte> plain
    )
    {
        var isDes = Engine == PemEngine.Des;
        using var pinned = new Secret(key);
        var cipher = new CbcBlockCipher(isDes ? new DesEngine() : new RC2Engine());
        ICipherParameters parameters = isDes
            ? new KeyParameter(pinned.Array)
            : new RC2Parameters(pinned.Array);
        cipher.Init(false, new ParametersWithIV(parameters, vector));
        for (var at = 0; at < data.Length; at += BlockSize)
        {
            cipher.ProcessBlock(data[at..], plain[at..]);
        }
    }
}
