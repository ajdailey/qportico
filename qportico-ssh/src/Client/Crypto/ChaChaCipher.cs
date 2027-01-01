using System.Buffers.Binary;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// ChaCha20-Poly1305 as OpenSSH composes it (draft-ietf-sshm-chacha20-poly1305). The length is
/// encrypted with a key of its own; the nonce is the sequence number, so a number must never come
/// twice under one key. BouncyCastle keeps the MAC's key of each packet, which is used only once.
/// </summary>
internal sealed class ChaChaCipher : PacketCipher
{
    /// <summary>The key of the packet, then the key of its length.</summary>
    internal const int KeySize = 2 * _halfSize;

    private const int _halfSize = ChaChaStream.KeySize;
    private const int _blockSize = 8;
    private const int _tagSize = 16;
    private const int _streamBlock = 64;

    private readonly Secret _packetKey;
    private readonly Secret _lengthKey;
    private readonly ChaChaStream _stream = new();
    private readonly Poly1305 _mac = new();

    internal ChaChaCipher(ReadOnlySpan<byte> key)
        : base(_blockSize, _tagSize, lengthApart: true)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(key.Length, KeySize);
        _packetKey = new Secret(key[.._halfSize]);
        _lengthKey = new Secret(key[_halfSize..]);
    }

    private protected override bool HidesLength => true;

    protected override uint ReadLength(uint sequence, ReadOnlySpan<byte> head)
    {
        Span<byte> length = stackalloc byte[LengthSize];
        try
        {
            _stream.Start(_lengthKey, sequence);
            _stream.ProcessBytes(head, length);
        }
        finally
        {
            _stream.Clear();
        }
        return BinaryPrimitives.ReadUInt32BigEndian(length);
    }

    protected internal override void Protect(uint sequence, Span<byte> packet)
    {
        var length = packet[..LengthSize];
        var body = packet[LengthSize..^_tagSize];
        try
        {
            _stream.Start(_lengthKey, sequence);
            _stream.ProcessBytes(length, length);
            StartPacket(sequence);
            _stream.ProcessBytes(body, body);
        }
        finally
        {
            _stream.Clear();
        }
        _mac.BlockUpdate(packet[..^_tagSize]);
        _mac.DoFinal(packet[^_tagSize..]);
    }

    protected override void Unprotect(uint sequence, Span<byte> packet)
    {
        Span<byte> tag = stackalloc byte[_tagSize];
        try
        {
            StartPacket(sequence);
            _mac.BlockUpdate(packet[..^_tagSize]);
            _mac.DoFinal(tag);
            if (!CryptographicOperations.FixedTimeEquals(tag, packet[^_tagSize..]))
            {
                throw Failure();
            }
            var body = packet[LengthSize..^_tagSize];
            _stream.ProcessBytes(body, body);
        }
        finally
        {
            _stream.Clear();
        }
    }

    /// <summary>
    /// Call it only when no packet is under way, on any thread: the rest of that packet would be encrypted with a
    /// key of zeros.
    /// </summary>
    public override void Dispose()
    {
        _packetKey.Dispose();
        _lengthKey.Dispose();
        _stream.ClearAll();
        // Takes the key of the last packet out.
        _mac.Init(new KeyParameter(new byte[_halfSize]));
    }

    /// <summary>
    /// Keys the MAC from block 0 of the packet's stream; the data starts at block 1. The caller clears the stream.
    /// </summary>
    private void StartPacket(uint sequence)
    {
        Span<byte> block = stackalloc byte[_streamBlock];
        try
        {
            Secret.Clear(block);
            _stream.Start(_packetKey, sequence);
            _stream.ProcessBytes(block, block);
            _mac.Init(new KeyParameter(block[.._halfSize]));
        }
        finally
        {
            Secret.Clear(block);
        }
    }
}
