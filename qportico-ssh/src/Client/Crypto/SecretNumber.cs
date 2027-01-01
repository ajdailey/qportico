using System.Runtime.InteropServices;

namespace QPortico.Ssh.Client.Crypto;

/// <summary>
/// The few operations on the secret numbers of a key that .NET and BouncyCastle do only with big integers
/// nobody can clear. All numbers are not negative, with the high byte first. The steps depend on the
/// lengths only.
/// </summary>
internal static class SecretNumber
{
    private const int _limbSize = sizeof(ulong);

    /// <summary>Computes a value modulo another.</summary>
    /// <param name="value">The value.</param>
    /// <param name="modulus">Not zero.</param>
    /// <param name="result">As long as the modulus.</param>
    internal static void Remainder(
        ReadOnlySpan<byte> value,
        ReadOnlySpan<byte> modulus,
        Span<byte> result
    )
    {
        var limbs = (modulus.Length + _limbSize - 1) / _limbSize;
        using var buffer = new Secret(3 * limbs * _limbSize);
        var all = MemoryMarshal.Cast<byte, ulong>(buffer.Span);
        var divisor = all[..limbs];
        var rest = all[limbs..(2 * limbs)];
        var less = all[(2 * limbs)..];
        Read(modulus, divisor);
        foreach (var part in value)
        {
            for (var bit = 7; bit >= 0; bit--)
            {
                var carry = ((ulong)part >> bit) & 1;
                foreach (ref var limb in rest)
                {
                    var next = limb >> 63;
                    limb = (limb << 1) | carry;
                    carry = next;
                }
                var borrow = Subtract(rest, divisor, less);
                // Taken when the shifted number has one more bit, or is not below the divisor.
                var mask = unchecked(0 - (carry | (borrow ^ 1)));
                for (var i = 0; i < limbs; i++)
                {
                    rest[i] = (less[i] & mask) | (rest[i] & ~mask);
                }
            }
        }
        Write(rest, result);
    }

    /// <summary>Multiplies two numbers.</summary>
    /// <param name="a">A number.</param>
    /// <param name="b">A number.</param>
    /// <param name="result">As long as both together.</param>
    internal static void Multiply(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, Span<byte> result)
    {
        Secret.Clear(result);
        for (var i = 1; i <= a.Length; i++)
        {
            var carry = 0;
            for (var k = 1; k <= b.Length; k++)
            {
                ref var place = ref result[^(i + k - 1)];
                var sum = (a[^i] * b[^k]) + place + carry;
                place = (byte)sum;
                carry = sum >> 8;
            }
            result[^(i + b.Length)] = (byte)carry;
        }
    }

    /// <summary>Whether a number is 1.</summary>
    internal static bool IsOne(ReadOnlySpan<byte> value)
    {
        var others = 0;
        foreach (var part in value[..^1])
        {
            others |= part;
        }
        return (others | (value[^1] ^ 1)) == 0;
    }

    /// <summary>Whether a number is above 0 and below a limit of the same length.</summary>
    internal static bool IsWithin(ReadOnlySpan<byte> value, ReadOnlySpan<byte> limit)
    {
        var borrow = 0;
        var any = 0;
        for (var i = 1; i <= value.Length; i++)
        {
            borrow = ((value[^i] - limit[^i] - borrow) >> 8) & 1;
            any |= value[^i];
        }
        return borrow == 1 && any != 0;
    }

    private static ulong Subtract(
        ReadOnlySpan<ulong> from,
        ReadOnlySpan<ulong> value,
        Span<ulong> result
    )
    {
        var borrow = 0UL;
        for (var i = 0; i < result.Length; i++)
        {
            var difference = (UInt128)from[i] - value[i] - borrow;
            result[i] = (ulong)difference;
            borrow = (ulong)(difference >> 64) & 1;
        }
        return borrow;
    }

    /// <summary>Splits a number into limbs that are zero, the low one first.</summary>
    private static void Read(ReadOnlySpan<byte> value, Span<ulong> limbs)
    {
        for (var i = 0; i < value.Length; i++)
        {
            limbs[i / _limbSize] |= (ulong)value[^(i + 1)] << (8 * (i % _limbSize));
        }
    }

    private static void Write(ReadOnlySpan<ulong> limbs, Span<byte> value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            value[^(i + 1)] = (byte)(limbs[i / _limbSize] >> (8 * (i % _limbSize)));
        }
    }
}
