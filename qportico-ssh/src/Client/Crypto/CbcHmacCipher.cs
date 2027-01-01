using System.Security.Cryptography;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// A block cipher in CBC mode with HMAC (RFC 4253 Sec 6.3), in both MAC forms. Weak: only for a host
/// for which that is allowed.
/// </summary>
/// <param name="cipher">Has its key, and belongs to this object from now on.</param>
/// <param name="vector">The initial vector, one block.</param>
/// <param name="hash">The hash of the MAC.</param>
/// <param name="macKey">Its key.</param>
/// <param name="encryptThenMac">Whether the MAC covers the encrypted packet.</param>
/// <param name="largest">The most <c>packet_length</c> can be; tests lower it.</param>
internal sealed class CbcHmacCipher(
    SymmetricAlgorithm cipher,
    ReadOnlySpan<byte> vector,
    HashAlgorithmName hash,
    ReadOnlySpan<byte> macKey,
    bool encryptThenMac,
    int largest = WireLimits.Packet
) : HmacCipher(cipher.BlockSize / 8, hash, macKey, encryptThenMac, largest)
{
    /// <summary>The vector of the next block: the last encrypted one, also of the packet before.</summary>
    private readonly Secret _next = new(vector);

    protected override void Encrypt(Span<byte> blocks)
    {
        if (blocks.IsEmpty)
        {
            return;
        }
        cipher.EncryptCbc(blocks, _next.Span, blocks, PaddingMode.None);
        blocks[^_next.Length..].CopyTo(_next.Span);
    }

    protected override void Decrypt(Span<byte> blocks)
    {
        if (blocks.IsEmpty)
        {
            return;
        }
        Span<byte> last = stackalloc byte[_next.Length];
        blocks[^last.Length..].CopyTo(last);
        cipher.DecryptCbc(blocks, _next.Span, blocks, PaddingMode.None);
        last.CopyTo(_next.Span);
    }

    public override void Dispose()
    {
        cipher.Dispose();
        _next.Dispose();
        base.Dispose();
    }
}
