using System.Buffers.Binary;

namespace QPortico.Ssh.Tests.Fixture;

/// <summary>Reads and writes the length-prefixed strings of the SSH encoding (RFC 4251).</summary>
internal static class SshBlob
{
    /// <summary>Takes the next string off the data.</summary>
    /// <exception cref="InvalidDataException">The data ends too early.</exception>
    internal static byte[] Take(ref ReadOnlySpan<byte> data)
    {
        if (
            !BinaryPrimitives.TryReadUInt32BigEndian(data, out var length)
            || length > (uint)(data.Length - sizeof(uint))
        )
        {
            throw new InvalidDataException("The SSH data ends too early.");
        }
        var value = data.Slice(sizeof(uint), (int)length).ToArray();
        data = data[(sizeof(uint) + (int)length)..];
        return value;
    }

    /// <summary>Joins strings, each with its length in front.</summary>
    internal static byte[] Join(params IEnumerable<byte[]> values)
    {
        using var blob = new MemoryStream();
        Span<byte> length = stackalloc byte[sizeof(uint)];
        foreach (var value in values)
        {
            BinaryPrimitives.WriteInt32BigEndian(length, value.Length);
            blob.Write(length);
            blob.Write(value);
        }
        return blob.ToArray();
    }
}
