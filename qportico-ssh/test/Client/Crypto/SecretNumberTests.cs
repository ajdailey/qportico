using System.Numerics;
using QPortico.Ssh.Client.Crypto;

namespace QPortico.Ssh.Tests.Client.Crypto;

/// <summary>Compares each operation with .NET's big integers.</summary>
public sealed class SecretNumberTests
{
    private const int _cases = 3_000;

    private readonly SeededRandom _random = new(20_261_225);

    [Fact]
    public void Remainders_match()
    {
        for (var i = 0; i < _cases; i++)
        {
            var value = Next(_random.Next(1, 60));
            var modulus = Next(_random.Next(1, 40));
            if (Number(modulus).IsZero)
            {
                continue;
            }
            var result = new byte[modulus.Length];

            SecretNumber.Remainder(value, modulus, result);

            Assert.Equal(Number(value) % Number(modulus), Number(result));
        }
    }

    [Fact]
    public void Products_match()
    {
        for (var i = 0; i < _cases; i++)
        {
            var a = Next(_random.Next(1, 40));
            var b = Next(_random.Next(1, 40));
            var result = _random.Bytes(a.Length + b.Length);

            SecretNumber.Multiply(a, b, result);

            Assert.Equal(Number(a) * Number(b), Number(result));
        }
    }

    [Fact]
    public void Comparisons_match()
    {
        for (var i = 0; i < _cases; i++)
        {
            var value = Next(_random.Next(1, 5));
            var limit = _random.Next(4) == 0 ? [.. value] : Next(value.Length);

            Assert.Equal(Number(value).IsOne, SecretNumber.IsOne(value));
            Assert.Equal(
                Number(value) > 0 && Number(value) < Number(limit),
                SecretNumber.IsWithin(value, limit)
            );
        }
    }

    /// <summary>Random bytes with runs of the values at which a carry or a borrow goes on.</summary>
    private byte[] Next(int length)
    {
        var value = _random.Bytes(length);
        var edge = (byte)(_random.Next(2) == 0 ? 0 : 0xFF);
        var at = _random.Next(length);
        value.AsSpan(at, _random.Next(length - at + 1)).Fill(edge);
        if (_random.Next(8) == 0)
        {
            value.AsSpan().Clear();
            value[^1] = (byte)_random.Next(3);
        }
        return value;
    }

    private static BigInteger Number(byte[] value) =>
        new(value, isUnsigned: true, isBigEndian: true);
}
