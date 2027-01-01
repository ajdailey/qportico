using System.Buffers.Binary;
using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// AES-GCM (RFC 5647). The length stays readable and is authenticated. The nonce is 4 fixed bytes
/// and an 8-byte counter, which goes up by one for each packet; the sequence number is not used.
/// </summary>
internal sealed class GcmCipher : PacketCipher
{
    internal const int NonceSize = 12;

    private const int _fixedSize = 4;
    private const int _blockSize = 16;
    private const int _tagSize = 16;

    private readonly AesGcm _aes;
    private readonly Secret _nonce;

    internal GcmCipher(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce)
        : base(_blockSize, _tagSize, lengthApart: true)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(nonce.Length, NonceSize);
        _aes = new AesGcm(key, _tagSize);
        _nonce = new Secret(nonce);
    }

    protected internal override void Protect(uint sequence, Span<byte> packet)
    {
        var body = packet[LengthSize..^_tagSize];
        _aes.Encrypt(_nonce.Span, body, body, packet[^_tagSize..], packet[..LengthSize]);
        Count();
    }

    protected override void Unprotect(uint sequence, Span<byte> packet)
    {
        var body = packet[LengthSize..^_tagSize];
        try
        {
            _aes.Decrypt(_nonce.Span, body, packet[^_tagSize..], body, packet[..LengthSize]);
        }
        catch (AuthenticationTagMismatchException)
        {
            throw Failure();
        }
        Count();
    }

    public override void Dispose()
    {
        _aes.Dispose();
        _nonce.Dispose();
    }

    private void Count()
    {
        var counter = _nonce.Span[_fixedSize..];
        BinaryPrimitives.WriteUInt64BigEndian(
            counter,
            unchecked(BinaryPrimitives.ReadUInt64BigEndian(counter) + 1)
        );
    }
}
