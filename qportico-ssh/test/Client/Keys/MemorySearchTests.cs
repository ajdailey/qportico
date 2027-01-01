using System.Formats.Asn1;
using System.Security.Cryptography;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Which copies of an RSA key the search takes for those of OpenSSL, in every cut new blocks can make.</summary>
public sealed class MemorySearchTests
{
    /// <summary>More of the memory in front than any form of the key needs, and a multiple of 16.</summary>
    private const int _start = 2_048;

    private const int _needle = 16;

    /// <summary>Enough to have every combination of lengths and leading zeros that a key often has.</summary>
    private const int _keys = 200;

    /// <summary>New blocks cut the front at a multiple of 16 and the end anywhere.</summary>
    [Fact]
    public void Every_cut_of_the_whole_key_is_taken()
    {
        foreach (var (document, _, numbers) in Keys())
        {
            foreach (var offset in numbers.Select(number => Needle(document, number)))
            {
                var owner = MemorySearch.Document(document, offset);
                for (var front = 0; front <= offset; front += 16)
                {
                    Cut(document, front, offset, owner, isTaken: true);
                }
            }
        }
    }

    /// <summary>
    /// A new block can end its bytes anywhere, too. A number that is then whole in front, with its zero or without, but
    /// has nothing of its header looks like a copy of the number, and counts as one.
    /// </summary>
    [Fact]
    public void Only_a_cut_right_at_a_number_is_refused()
    {
        foreach (var (document, _, numbers) in Keys())
        {
            foreach (var number in numbers)
            {
                var offset = Needle(document, number);
                var owner = MemorySearch.Document(document, offset);
                var start = document.AsSpan().IndexOf(number);
                for (var front = 0; front <= offset; front++)
                {
                    var isAlone = front == start || (front == start - 1 && number[0] >= 0x80);
                    var memory = Memory(document, front, document.Length);
                    Assert.Equal(!isAlone, owner(memory, _start + offset, true));
                    Assert.False(owner(memory, _start + offset, false));
                }
            }
        }
    }

    [Fact]
    public void Every_cut_of_another_form_is_refused()
    {
        foreach (var (document, others, numbers) in Keys())
        {
            foreach (var number in numbers)
            {
                var offset = Needle(document, number);
                var owner = MemorySearch.Document(document, offset);
                var needle = document.AsSpan(offset, _needle);
                foreach (var other in others.Append([0, .. number]))
                {
                    var place = other.AsSpan().IndexOf(needle);
                    for (var front = 0; front <= place; front += 16)
                    {
                        Cut(other, front, place, owner, isTaken: false);
                    }
                }
            }
        }
    }

    /// <summary>Blocks start at multiples of 16, so a key at another place is not the one that OpenSSL frees.</summary>
    [Fact]
    public void A_whole_key_at_another_place_is_refused()
    {
        var (document, _, numbers) = Keys().First();
        foreach (var offset in numbers.Select(number => Needle(document, number)))
        {
            var owner = MemorySearch.Document(document, offset);
            for (var shift = 0; shift < 16; shift++)
            {
                var memory = new byte[2 * _start];
                document.CopyTo(memory, _start + shift);
                Assert.Equal(shift == 0, owner(memory, _start + shift + offset, true));
            }
        }
    }

    [Fact]
    public void A_key_with_a_number_at_the_place_of_another_form_is_refused()
    {
        var (document, others, numbers) = Keys().First();
        var start = document.AsSpan().IndexOf(numbers[^1]);

        Assert.True(MemorySearch.IsTold(document, others));
        Assert.True(MemorySearch.IsTold(document, [.. new byte[(start + 1) % 16], .. numbers[^1]]));
        Assert.False(MemorySearch.IsTold(document, [.. new byte[start % 16], .. numbers[^1]]));

        // The first private number starts a block when it has a zero in front.
        var other = Numbers();
        other.D![0] = 0x80;
        Assert.False(MemorySearch.IsTold(Document(other)));
    }

    /// <summary>Tries every end from the needle's on.</summary>
    private static void Cut(byte[] form, int front, int place, Owner owner, bool isTaken)
    {
        var memory = Memory(form, front, place + _needle);
        for (var end = place + _needle; end <= form.Length; end++)
        {
            if (owner(memory, _start + place, true) != isTaken)
            {
                Assert.Fail($"{front} to {end} of {form.Length}, the needle at {place}");
            }
            if (end < form.Length)
            {
                memory[_start + end] = form[end];
            }
        }
    }

    /// <summary>A block that starts with this part of a form, between bytes that never agree with it.</summary>
    private static byte[] Memory(byte[] form, int front, int end)
    {
        var memory = new byte[2 * _start];
        for (var i = 0; i < form.Length; i++)
        {
            memory[_start + i] = (byte)(i >= front && i < end ? form[i] : ~form[i]);
        }
        return memory;
    }

    /// <summary>The middle of a number, as the search for a key has it.</summary>
    private static int Needle(byte[] document, byte[] number) =>
        document.AsSpan().IndexOf(number) + (number.Length / 2) - (_needle / 2);

    /// <summary>Keys the search accepts, with their other forms and their private numbers without leading zeros.</summary>
    private static IEnumerable<(byte[] Document, byte[][] Others, byte[][] Numbers)> Keys()
    {
        for (var count = 0; count < _keys; )
        {
            var numbers = Numbers();
            var document = Document(numbers);
            var others = KeyMemoryFiles.OtherForms(numbers);
            if (!MemorySearch.IsTold(document, others))
            {
                continue;
            }
            count++;
            byte[][] all =
            [
                numbers.D!,
                numbers.P!,
                numbers.Q!,
                numbers.DP!,
                numbers.DQ!,
                numbers.InverseQ!,
            ];
            yield return (document, others, [.. all.Select(Trim)]);
        }
    }

    /// <summary>
    /// Random numbers with the lengths of a key of 2048 bits: the place of each depends on nothing else. One in ten
    /// is a byte short; in a real key one in 256 is.
    /// </summary>
    private static RSAParameters Numbers() =>
        new()
        {
            Modulus = Number(256, 0x80),
            Exponent = [1, 0, 1],
            D = Number(256),
            P = Number(128, 0x80),
            Q = Number(128, 0x80),
            DP = Number(128),
            DQ = Number(128),
            InverseQ = Number(128),
        };

    private static byte[] Number(int length, byte least = 0)
    {
        var number = RandomNumberGenerator.GetBytes(length);
        number[0] |= least;
        if (least == 0 && RandomNumberGenerator.GetInt32(10) == 0)
        {
            number[0] = 0;
        }
        // No more zeros, so that the writer takes each.
        number[1] = (byte)((number[1] & 0xFE) | 2);
        return number;
    }

    private static byte[] Trim(byte[] number) => number.AsSpan().TrimStart((byte)0).ToArray();

    /// <summary>The key in PKCS #8.</summary>
    private static byte[] Document(RSAParameters numbers)
    {
        var inner = new AsnWriter(AsnEncodingRules.DER);
        using (inner.PushSequence())
        {
            inner.WriteInteger(0);
            foreach (
                var number in (byte[]?[])
                    [
                        numbers.Modulus,
                        numbers.Exponent,
                        numbers.D,
                        numbers.P,
                        numbers.Q,
                        numbers.DP,
                        numbers.DQ,
                        numbers.InverseQ,
                    ]
            )
            {
                inner.WriteIntegerUnsigned(Trim(number!));
            }
        }
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteInteger(0);
            using (writer.PushSequence())
            {
                writer.WriteObjectIdentifier("1.2.840.113549.1.1.1");
                writer.WriteNull();
            }
            writer.WriteOctetString(inner.Encode());
        }
        return writer.Encode();
    }
}
