using System.Buffers.Binary;

namespace QPortico.Ssh.Tests.Client;

/// <summary>
/// Changes valid messages at random. One seed always gives the same cases. The variables
/// <c>QPORTICO_FUZZ_CASES</c> and <c>QPORTICO_FUZZ_SEED</c> give a longer run other cases.
/// </summary>
internal sealed class Mutator(int seed, IReadOnlyList<byte[]> samples)
{
    /// <summary>The cases for each parser.</summary>
    internal static readonly int Cases = TestSettings.Number(
        "QPORTICO_FUZZ_CASES",
        100_000,
        1,
        int.MaxValue
    );

    internal static readonly int Seed = TestSettings.Number(
        "QPORTICO_FUZZ_SEED",
        20_261_224,
        int.MinValue,
        int.MaxValue
    );

    /// <summary>Lengths near the limits of the types and of our bounds.</summary>
    private static readonly uint[] _lengths =
    [
        0,
        1,
        4,
        32,
        64,
        65,
        1_024,
        4_096,
        4_097,
        16_384,
        16_385,
        65_535,
        65_536,
        65_537,
        0x7FFF_FFFF,
        0x8000_0000,
        0xFFFF_FFFC,
        0xFFFF_FFFF,
    ];

    private readonly SeededRandom _random = new(seed);

    internal byte[] Next()
    {
        if (_random.Next(20) == 0)
        {
            return _random.Bytes(_random.Next(200));
        }
        var value = samples[_random.Next(samples.Count)].ToArray();
        for (var changes = _random.Next(1, 5); changes > 0; changes--)
        {
            value = Change(value);
        }
        return value;
    }

    private byte[] Change(byte[] value)
    {
        if (value.Length == 0)
        {
            return _random.Bytes(_random.Next(1, 20));
        }
        var at = _random.Next(value.Length);
        switch (_random.Next(8))
        {
            case 0:
                value[at] ^= (byte)(1 << _random.Next(8));
                return value;
            case 1:
                value[at] = (byte)_random.Next(256);
                return value;
            case 2:
                return value[..at];
            case 3:
                return
                [
                    .. value.AsSpan(0, at),
                    .. _random.Bytes(_random.Next(1, 20)),
                    .. value.AsSpan(at),
                ];
            case 4:
                var end = _random.Next(at, value.Length);
                return [.. value.AsSpan(0, at), .. value.AsSpan(end)];
            case 5 or 6 when at + sizeof(uint) <= value.Length:
                var place = value.AsSpan(at);
                var length = BinaryPrimitives.ReadUInt32BigEndian(place);
                length =
                    _random.Next(2) == 0
                        ? _lengths[_random.Next(_lengths.Length)]
                        : unchecked(length + (uint)_random.Next(-4, 5));
                BinaryPrimitives.WriteUInt32BigEndian(place, length);
                return value;
            default:
                var other = samples[_random.Next(samples.Count)];
                return [.. value.AsSpan(0, at), .. other.AsSpan(_random.Next(other.Length))];
        }
    }
}
