using System.Numerics;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Computes pi, from which published constants are taken.</summary>
internal static class PiDigits
{
    /// <summary>The whole part of 2^bits times pi, by Machin's formula.</summary>
    internal static BigInteger Whole(int bits)
    {
        const int spare = 64;
        var one = BigInteger.One << (bits + spare);
        return ((16 * ArcTangent(5, one)) - (4 * ArcTangent(239, one))) >> spare;
    }

    private static BigInteger ArcTangent(int inverse, BigInteger one)
    {
        var power = one / inverse;
        var sum = power;
        for (var n = 3; !power.IsZero; n += 2)
        {
            power /= -inverse * inverse;
            sum += power / n;
        }
        return sum;
    }
}
