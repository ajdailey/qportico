using System.Buffers.Binary;
using System.Security.Cryptography;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// A cipher with a separate MAC, in both forms. With <c>-etm</c> the MAC covers the encrypted
/// packet, and the length stays readable. The older form (RFC 4253 Sec 6.4) encrypts the length
/// with the packet and covers the plain text, so the length is used before it is verified.
/// </summary>
/// <remarks>
/// For the older form, every damage has the same result: the same count of bytes is asked for, the
/// largest packet, and then the one failure is thrown. A connection that ended earlier would show
/// what the length decrypted to (CVE-2008-5161). A length that is not allowed is replaced by a random
/// one that is, and from there on both take the same steps. So neither the bytes asked for nor the
/// time after the last one tells the two apart.
/// </remarks>
internal abstract class HmacCipher : PacketCipher
{
    private readonly bool _encryptThenMac;
    private readonly int _blockSize;
    private readonly IncrementalHash _mac;

    /// <summary>The largest packet of the older form, without its tag: whole blocks.</summary>
    private readonly int _largest;

    /// <summary>The bytes of this packet that are decrypted; 0 before its first block.</summary>
    private int _plain;

    /// <summary>Whether the packet's own length is not allowed.</summary>
    private bool _replaced;

    /// <summary>Whether the packet is refused, and the rest of the largest one still arrives.</summary>
    private bool _damaged;

    protected HmacCipher(
        int blockSize,
        HashAlgorithmName hash,
        ReadOnlySpan<byte> macKey,
        bool encryptThenMac,
        int largest
    )
        : this(blockSize, IncrementalHash.CreateHMAC(hash, macKey), encryptThenMac, largest) { }

    private HmacCipher(int blockSize, IncrementalHash mac, bool encryptThenMac, int largest)
        : base(blockSize, mac.HashLengthInBytes, lengthApart: encryptThenMac, largest)
    {
        // Otherwise the largest packet would not end where the rest of a damaged one is read to.
        if (largest % blockSize != 0)
        {
            throw new ArgumentException("Not whole blocks.", nameof(largest));
        }
        _blockSize = blockSize;
        _mac = mac;
        _encryptThenMac = encryptThenMac;
        _largest = largest;
    }

    /// <summary>Encrypts whole blocks in place, going on where the last call ended.</summary>
    protected abstract void Encrypt(Span<byte> blocks);

    /// <summary>Decrypts whole blocks in place, going on where the last call ended.</summary>
    protected abstract void Decrypt(Span<byte> blocks);

    protected internal sealed override void Protect(uint sequence, Span<byte> packet)
    {
        var body = packet[..^TagSize];
        var tag = packet[^TagSize..];
        if (_encryptThenMac)
        {
            Encrypt(body[LengthSize..]);
            ComputeTag(sequence, body, tag);
        }
        else
        {
            ComputeTag(sequence, body, tag);
            Encrypt(body);
        }
    }

    protected sealed override void Unprotect(uint sequence, Span<byte> packet)
    {
        if (!IsAuthentic(sequence, packet))
        {
            throw Failure();
        }
        Decrypt(packet[LengthSize..^TagSize]);
    }

    protected sealed override bool Advance(uint sequence, Span<byte> packet)
    {
        if (_encryptThenMac)
        {
            return base.Advance(sequence, packet);
        }
        if (_plain == 0)
        {
            Decrypt(packet);
            _plain = _blockSize;
            // Made for a good packet too, so that the time for it says nothing.
            var other = RandomSize();
            var length = BinaryPrimitives.ReadUInt32BigEndian(packet);
            _replaced = !IsAllowed(length);
            Needed = TagSize + (_replaced ? other : LengthSize + (int)length);
            return false;
        }
        if (_damaged)
        {
            Drain(sequence, packet);
            throw Failure();
        }
        Decrypt(packet[_plain..^TagSize]);
        _plain = packet.Length - TagSize;
        // Both are evaluated: a replaced length costs the same.
        if (IsAuthentic(sequence, packet) & !_replaced)
        {
            _plain = 0;
            return true;
        }
        if (_plain == _largest)
        {
            throw Failure();
        }
        _damaged = true;
        Needed = _largest + TagSize;
        return false;
    }

    public override void Dispose() => _mac.Dispose();

    /// <summary>The size of a packet without its tag, each allowed one as likely as the others.</summary>
    private int RandomSize() =>
        _blockSize
        * RandomNumberGenerator.GetInt32(
            (LengthSize + LeastLength + _blockSize - 1) / _blockSize,
            (_largest / _blockSize) + 1
        );

    /// <summary>
    /// Handles the rest of the largest packet as if it were good, so the work in all does not depend on
    /// how long the damaged one claimed to be.
    /// </summary>
    private void Drain(uint sequence, Span<byte> packet)
    {
        var rest = packet[_plain..];
        Decrypt(rest[..^TagSize]);
        IsAuthentic(sequence, rest);
    }

    private bool IsAuthentic(uint sequence, ReadOnlySpan<byte> packet)
    {
        Span<byte> tag = stackalloc byte[LargestTag];
        tag = tag[..TagSize];
        ComputeTag(sequence, packet[..^TagSize], tag);
        return CryptographicOperations.FixedTimeEquals(tag, packet[^TagSize..]);
    }

    /// <summary>Computes the MAC of a packet. A test overrides it to see which work is done.</summary>
    private protected virtual void ComputeTag(
        uint sequence,
        ReadOnlySpan<byte> packet,
        Span<byte> tag
    )
    {
        Span<byte> number = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(number, sequence);
        _mac.AppendData(number);
        _mac.AppendData(packet);
        _mac.GetHashAndReset(tag);
    }
}
