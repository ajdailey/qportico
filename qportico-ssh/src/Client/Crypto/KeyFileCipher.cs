using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Decrypts the private part of a key file. The names are those of the transport's ciphers. The older
/// ones protect no connection here: a user can have a file in them.
/// </summary>
/// <param name="Name">The cipher's SSH name.</param>
/// <param name="KeySize">The bytes of its key.</param>
/// <param name="VectorSize">The bytes of its initial vector.</param>
/// <param name="BlockSize">The data is a multiple of this many bytes.</param>
/// <param name="TagSize">The bytes of the tag behind the data; 0 for a cipher without one.</param>
internal sealed record KeyFileCipher(
    string Name,
    int KeySize,
    int VectorSize,
    int BlockSize,
    int TagSize
)
{
    private const int _streamBlock = 64;

    private static readonly KeyFileCipher[] _all =
    [
        new("aes256-ctr", 32, 16, 16, 0),
        new("aes192-ctr", 24, 16, 16, 0),
        new("aes128-ctr", 16, 16, 16, 0),
        new("aes256-cbc", 32, 16, 16, 0),
        new("aes192-cbc", 24, 16, 16, 0),
        new("aes128-cbc", 16, 16, 16, 0),
        new("3des-cbc", 24, 8, 8, 0),
        new("aes256-gcm@openssh.com", 32, 12, 16, 16),
        new("aes128-gcm@openssh.com", 16, 12, 16, 16),
        new("chacha20-poly1305@openssh.com", 64, 0, 8, 16),
    ];

    /// <summary>The only cipher of PuTTY's files.</summary>
    internal static KeyFileCipher Putty { get; } = Find("aes256-cbc");

    /// <exception cref="NotSupportedException">No cipher has the name.</exception>
    internal static KeyFileCipher Find(string name) =>
        Array.Find(_all, cipher => cipher.Name == name)
        ?? throw new NotSupportedException("Its encryption is not supported.");

    /// <summary>Decrypts in place.</summary>
    /// <param name="material">The key, then the vector.</param>
    /// <param name="data">Whole blocks.</param>
    /// <param name="tag">As long as <see cref="TagSize"/>.</param>
    /// <returns>False when the tag is wrong; the data is then of no use.</returns>
    internal bool Decrypt(ReadOnlySpan<byte> material, Span<byte> data, ReadOnlySpan<byte> tag)
    {
        var key = material[..KeySize];
        var vector = material.Slice(KeySize, VectorSize);
        if (TagSize > 0)
        {
            return VectorSize == 0 ? OpenChaCha(key, data, tag) : OpenGcm(key, vector, data, tag);
        }
        if (Name.EndsWith("-ctr", StringComparison.Ordinal))
        {
            using var counter = new AesCounter(key, vector);
            counter.Apply(data);
            return true;
        }
        if (BlockSize == 8)
        {
            CbcDecryption.TripleDes(key, vector, data);
        }
        else
        {
            CbcDecryption.Aes(key, vector, data);
        }
        return true;
    }

    private static bool OpenGcm(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        Span<byte> data,
        ReadOnlySpan<byte> tag
    )
    {
        using var gcm = new AesGcm(key, tag.Length);
        try
        {
            gcm.Decrypt(nonce, data, tag, data);
            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            // The answer: the passphrase is wrong.
            return false;
        }
    }

    /// <summary>
    /// A packet of <see cref="ChaChaCipher"/> with the number 0 and no length: the second half of the key
    /// is not used.
    /// </summary>
    private static bool OpenChaCha(
        ReadOnlySpan<byte> key,
        Span<byte> data,
        ReadOnlySpan<byte> expected
    )
    {
        using var streamKey = new Secret(key[..ChaChaStream.KeySize]);
        using var first = new Secret(_streamBlock);
        Span<byte> tag = stackalloc byte[16];
        var stream = new ChaChaStream();
        try
        {
            stream.Start(streamKey, number: 0);
            stream.ProcessBytes(first.Span, first.Span);
            var mac = new Poly1305();
            mac.Init(new KeyParameter(first.Span[..32]));
            mac.BlockUpdate(data);
            mac.DoFinal(tag);
            if (!CryptographicOperations.FixedTimeEquals(tag, expected))
            {
                return false;
            }
            stream.ProcessBytes(data, data);
            return true;
        }
        finally
        {
            stream.ClearAll();
        }
    }
}
