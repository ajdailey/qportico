using System.Security.Cryptography;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>AES in counter mode with HMAC-SHA-2 (RFC 4344, RFC 6668), in both MAC forms.</summary>
internal sealed class CtrHmacCipher(
    ReadOnlySpan<byte> key,
    ReadOnlySpan<byte> counter,
    HashAlgorithmName hash,
    ReadOnlySpan<byte> macKey,
    bool encryptThenMac,
    int largest = WireLimits.Packet
) : HmacCipher(AesCounter.BlockSize, hash, macKey, encryptThenMac, largest)
{
    private readonly AesCounter _aes = new(key, counter);

    protected override void Encrypt(Span<byte> blocks) => _aes.Apply(blocks);

    protected override void Decrypt(Span<byte> blocks) => _aes.Apply(blocks);

    public override void Dispose()
    {
        _aes.Dispose();
        base.Dispose();
    }
}
