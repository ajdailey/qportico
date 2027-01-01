namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// Writes an RSA key as PKCS #8 (RFC 5958, RFC 8017 Appendix A.1.2) into a buffer of ours. .NET encodes the
/// numbers itself when it gets them one by one, and on Linux leaves two copies of each in memory.
/// </summary>
internal static class RsaEncoding
{
    private const byte _integer = 0x02;
    private const byte _octets = 0x04;
    private const byte _sequence = 0x30;

    /// <summary>The tag and the length of a value of up to 65,535 bytes, and a zero before a number.</summary>
    private const int _mostHeader = 5;

    /// <summary>The version 0 of both structures.</summary>
    private static ReadOnlySpan<byte> Version => [_integer, 1, 0];

    /// <summary>The identifier <c>rsaEncryption</c>, with its empty parameters.</summary>
    private static ReadOnlySpan<byte> Algorithm =>
        [0x30, 0x0D, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01, 0x05, 0x00];

    /// <summary>Writes a key.</summary>
    /// <param name="modulus">The product of the factors.</param>
    /// <param name="exponent">The public exponent.</param>
    /// <param name="d">The private exponent.</param>
    /// <param name="parts">The factors, the exponents for each, and the inverse of the second.</param>
    /// <param name="start">Where the key starts in the result; it goes to the end.</param>
    /// <returns>The buffer; the caller disposes it.</returns>
    internal static Secret Write(
        ReadOnlySpan<byte> modulus,
        ReadOnlySpan<byte> exponent,
        Secret d,
        ReadOnlySpan<Secret> parts,
        out int start
    )
    {
        var length = Algorithm.Length + (2 * Version.Length) + (3 * _mostHeader);
        length += modulus.Length + exponent.Length + d.Length + ((3 + parts.Length) * _mostHeader);
        foreach (var part in parts)
        {
            length += part.Length;
        }
        var buffer = new Secret(length);
        try
        {
            // From the end to the start, so each length is known when it is written.
            var target = buffer.Span;
            for (var i = parts.Length - 1; i >= 0; i--)
            {
                Number(ref target, parts[i].Span);
            }
            Number(ref target, d.Span);
            Number(ref target, exponent);
            Number(ref target, modulus);
            Bytes(ref target, Version);
            Header(ref target, _sequence, length - target.Length);
            Header(ref target, _octets, length - target.Length);
            Bytes(ref target, Algorithm);
            Bytes(ref target, Version);
            Header(ref target, _sequence, length - target.Length);
            start = target.Length;
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    private static void Number(ref Span<byte> target, scoped ReadOnlySpan<byte> value)
    {
        value = value.TrimStart((byte)0);
        Bytes(ref target, value);
        // The number is positive, and one byte at least.
        var hasZero = value.IsEmpty || value[0] >= 0x80;
        if (hasZero)
        {
            Bytes(ref target, [0]);
        }
        Header(ref target, _integer, value.Length + (hasZero ? 1 : 0));
    }

    private static void Header(ref Span<byte> target, byte tag, int length)
    {
        if (length < 0x80)
        {
            Bytes(ref target, [tag, (byte)length]);
        }
        else if (length <= byte.MaxValue)
        {
            Bytes(ref target, [tag, 0x81, (byte)length]);
        }
        else
        {
            Bytes(ref target, [tag, 0x82, checked((byte)(length >> 8)), (byte)length]);
        }
    }

    private static void Bytes(ref Span<byte> target, scoped ReadOnlySpan<byte> value)
    {
        value.CopyTo(target[^value.Length..]);
        target = target[..^value.Length];
    }
}
