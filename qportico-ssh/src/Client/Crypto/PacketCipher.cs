using System.Buffers.Binary;
using System.Security.Cryptography;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Protects the packets of one direction in place (RFC 4253 Sec 6). To open one, read
/// <see cref="Needed"/> bytes, call <see cref="Open"/>, and go on until it returns true. After an
/// exception the cipher opens nothing more.
/// </summary>
internal abstract class PacketCipher : IDisposable
{
    /// <summary>The bytes of <c>packet_length</c>.</summary>
    internal const int LengthSize = 4;

    /// <summary>Where the payload starts: after the two lengths.</summary>
    internal const int PayloadStart = LengthSize + 1;

    /// <summary>The largest tag a cipher here can have.</summary>
    internal const int LargestTag = 64;

    /// <summary>The buffer that holds every packet.</summary>
    internal const int BufferSize = LengthSize + WireLimits.Packet + LargestTag;

    /// <summary>
    /// The largest multiple <see cref="Seal"/> can fill a packet to: more could need over 255
    /// bytes of padding.
    /// </summary>
    internal const int LargestMultiple = 240;

    private const int _leastPadding = 4;

    /// <summary>The least <c>packet_length</c>: its padding's length, one byte and the padding.</summary>
    private protected const int LeastLength = 1 + 1 + _leastPadding;

    /// <summary>A packet has 16 bytes or more, its length included (RFC 4253 Sec 6).</summary>
    private const int _leastSealed = 12;

    private readonly int _blockSize;

    /// <summary>The bytes in front that the block multiple does not count.</summary>
    private readonly int _outside;

    private readonly int _headSize;

    /// <summary>The most <c>packet_length</c> can be.</summary>
    private readonly int _largest;

    private bool _failed;

    /// <summary>Sets the form of the packets.</summary>
    /// <param name="blockSize">What the encrypted part is a multiple of.</param>
    /// <param name="tagSize">The bytes after the packet that authenticate it.</param>
    /// <param name="lengthApart">
    /// True when <c>packet_length</c> is not part of the encrypted blocks.
    /// </param>
    /// <param name="largest">The most <c>packet_length</c> can be; tests lower it.</param>
    protected PacketCipher(
        int blockSize,
        int tagSize,
        bool lengthApart,
        int largest = WireLimits.Packet
    )
    {
        _largest = largest;
        _blockSize = blockSize;
        TagSize = tagSize;
        _outside = lengthApart ? LengthSize : 0;
        _headSize = lengthApart ? LengthSize : blockSize;
        Needed = _headSize;
    }

    /// <summary>
    /// How many bytes of the packet, counted from its start, <see cref="Open"/> needs next.
    /// </summary>
    internal int Needed { get; private protected set; }

    private protected int TagSize { get; }

    /// <summary>
    /// Whether <see cref="ReadLength"/> decrypts. No failure may then name the length, which nothing has
    /// verified.
    /// </summary>
    private protected virtual bool HidesLength => false;

    /// <summary>
    /// Takes the packet as far as it was asked for. When the result is true, the payload is plain and
    /// in the same place; until then nothing in the packet may be used.
    /// </summary>
    /// <param name="sequence">The packet's sequence number.</param>
    /// <param name="packet">Its first <see cref="Needed"/> bytes, the earlier ones unchanged.</param>
    /// <param name="payload">Where the payload is, when the result is true.</param>
    /// <returns>False when more bytes are needed.</returns>
    /// <exception cref="ProtocolException">The packet is damaged, or was changed on its way.</exception>
    internal bool Open(uint sequence, Span<byte> packet, out Range payload)
    {
        payload = default;
        if (_failed)
        {
            throw Failure();
        }
        if (packet.Length != Needed)
        {
            throw new ArgumentException($"{Needed} bytes are needed.", nameof(packet));
        }
        // Stays set when anything below throws.
        _failed = true;
        var complete = Advance(sequence, packet);
        if (complete)
        {
            payload = FindPayload(packet[..^TagSize]);
            Needed = _headSize;
        }
        _failed = false;
        return complete;
    }

    /// <summary>Adds padding to a payload and protects the packet.</summary>
    /// <param name="sequence">The packet's sequence number.</param>
    /// <param name="buffer">The payload stands at <see cref="PayloadStart"/>.</param>
    /// <param name="payloadLength">Its bytes; at least one.</param>
    /// <param name="multiple">
    /// Pads to a multiple of this many bytes, to hide the payload's length; 0 for the least padding.
    /// </param>
    /// <returns>The bytes to send, from the start of the buffer.</returns>
    internal int Seal(uint sequence, Span<byte> buffer, int payloadLength, int multiple = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(payloadLength);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(multiple, LargestMultiple);
        if (multiple % _blockSize != 0)
        {
            throw new ArgumentException("Not a multiple of the block size.", nameof(multiple));
        }
        var unit = Math.Max(multiple, _blockSize);
        var padding = unit - ((PayloadStart + payloadLength - _outside) % unit);
        while (padding < _leastPadding || 1 + payloadLength + padding < _leastSealed)
        {
            padding += unit;
        }
        var length = 1 + payloadLength + padding;
        if (length > _largest)
        {
            throw new ArgumentException("The payload is too long.", nameof(payloadLength));
        }
        BinaryPrimitives.WriteInt32BigEndian(buffer, length);
        buffer[LengthSize] = (byte)padding;
        RandomNumberGenerator.Fill(buffer.Slice(PayloadStart + payloadLength, padding));
        var total = LengthSize + length + TagSize;
        Protect(sequence, buffer[..total]);
        return total;
    }

    public abstract void Dispose();

    /// <summary>
    /// The only failure of a packet that is not authentic, whatever is wrong with it. Neither its
    /// text nor its type tells which check failed.
    /// </summary>
    protected static ProtocolException Failure() => new("A packet is damaged or was changed.");

    /// <summary>
    /// Handles one stage. The default is for a length that is known before the packet is
    /// decrypted: the length first, then the whole packet.
    /// </summary>
    protected virtual bool Advance(uint sequence, Span<byte> packet)
    {
        if (packet.Length == _headSize)
        {
            var length = ReadLength(sequence, packet);
            if (!IsAllowed(length))
            {
                throw new ProtocolException(
                    HidesLength
                        ? "A packet length is not allowed."
                        : $"A packet length of {length} is not allowed."
                );
            }
            Needed = LengthSize + (int)length + TagSize;
            return false;
        }
        Unprotect(sequence, packet);
        return true;
    }

    /// <summary>Reads <c>packet_length</c> without changing the packet.</summary>
    protected virtual uint ReadLength(uint sequence, ReadOnlySpan<byte> head) =>
        BinaryPrimitives.ReadUInt32BigEndian(head);

    /// <summary>Encrypts a whole packet and writes its tag into the bytes at its end.</summary>
    protected internal abstract void Protect(uint sequence, Span<byte> packet);

    /// <summary>Verifies a whole packet, then decrypts it.</summary>
    protected abstract void Unprotect(uint sequence, Span<byte> packet);

    /// <summary>Whether a packet can have this length: room for one byte, and whole blocks.</summary>
    protected bool IsAllowed(uint length) =>
        length is >= LeastLength
        && length <= (uint)_largest
        && (LengthSize - _outside + length) % (uint)_blockSize == 0;

    private static Range FindPayload(ReadOnlySpan<byte> packet)
    {
        var padding = packet[LengthSize];
        var end = packet.Length - padding;
        return padding < _leastPadding || end <= PayloadStart
            ? throw new ProtocolException($"A padding of {padding} bytes is not allowed.")
            : PayloadStart..end;
    }
}
