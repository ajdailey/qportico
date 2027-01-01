using System.Buffers.Binary;
using System.Text;

namespace QPortico.Ssh.Client.Wire;

/// <summary>
/// Writes the SSH types into the caller's buffer. The buffer's owner clears it when a message has a
/// secret; the writer keeps no copy. A value that does not fit throws
/// <see cref="ArgumentException"/>.
/// </summary>
internal ref struct WireWriter(Span<byte> target)
{
    private readonly Span<byte> _target = target;

    /// <summary>The bytes written so far.</summary>
    internal int Length { get; private set; }

    /// <summary>What was written so far.</summary>
    internal readonly ReadOnlySpan<byte> Written => _target[..Length];

    internal void Byte(byte value) => Take(1)[0] = value;

    internal void Boolean(bool value) => Byte(value ? (byte)1 : (byte)0);

    internal void UInt32(uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(Take(sizeof(uint)), value);

    /// <summary>Writes bytes without a length.</summary>
    internal void Bytes(ReadOnlySpan<byte> value) => value.CopyTo(Take(value.Length));

    internal void String(ReadOnlySpan<byte> value)
    {
        UInt32((uint)value.Length);
        Bytes(value);
    }

    /// <summary>Writes text as UTF-8, straight into the buffer.</summary>
    internal void Text(ReadOnlySpan<char> value)
    {
        var length = Encoding.UTF8.GetByteCount(value);
        UInt32((uint)length);
        Encoding.UTF8.GetBytes(value, Take(length));
    }

    internal void NameList(IReadOnlyList<string> names) => Text(string.Join(',', names));

    /// <summary>Writes a number that is not negative, in its shortest form.</summary>
    /// <param name="value">High byte first; zero bytes in front are allowed.</param>
    internal void Number(ReadOnlySpan<byte> value)
    {
        value = value.TrimStart((byte)0);
        var sign = !value.IsEmpty && value[0] >= 0x80;
        UInt32((uint)value.Length + (sign ? 1u : 0u));
        if (sign)
        {
            Byte(0);
        }
        Bytes(value);
    }

    private Span<byte> Take(int count)
    {
        if (count > _target.Length - Length)
        {
            throw new ArgumentException("The message is longer than its buffer.");
        }
        var part = _target.Slice(Length, count);
        Length += count;
        return part;
    }
}
