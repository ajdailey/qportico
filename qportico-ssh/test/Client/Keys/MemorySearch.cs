using System.Buffers.Binary;
using System.Formats.Asn1;
using System.Globalization;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Bytes to search for, and the libraries whose copies of them are expected.</summary>
/// <param name="Name">What they are.</param>
/// <param name="Bytes">The bytes.</param>
/// <param name="Owners">Each looks at the memory around one hit.</param>
internal sealed record Needle(string Name, byte[] Bytes, params Owner[] Owners)
{
    /// <summary>What the bytes can be a part of, for the report of a hit.</summary>
    internal Form[] Forms { get; init; } = [];
}

/// <summary>Tells from the memory around a hit whether it is a copy that the README lists.</summary>
/// <param name="memory">
/// The memory from a multiple of 16 on, with at least <see cref="MemorySearch.Around"/> bytes on both sides if there.
/// </param>
/// <param name="at">The place of the hit.</param>
/// <param name="inHeap">Whether it is in the heap of the C library, where OpenSSL works.</param>
internal delegate bool Owner(ReadOnlySpan<byte> memory, int at, bool inHeap);

/// <summary>Searches what another process can write to. Only Linux shows it.</summary>
internal static class MemorySearch
{
    /// <summary>More than an RSA key of 2048 bits in PKCS #8.</summary>
    internal const int Around = 2_048;

    /// <summary>The C library starts the content of a block at a multiple of this.</summary>
    private const int _step = 16;

    /// <summary>What is read at once. The search holds no more than this, whatever the process has.</summary>
    private const int _part = 1 << 24;

    /// <summary>Counts the hits of each needle that belong to none of its owners.</summary>
    internal static Dictionary<string, int> Run(int process, IReadOnlyList<Needle> needles)
    {
        var found = new Dictionary<string, int>();
        var part = new byte[_part + (2 * Around)];
        var byStart = new Needle[]?[1 << 16];
        foreach (var some in needles.GroupBy(each => each.Bytes[0] | (each.Bytes[1] << 8)))
        {
            byStart[some.Key] = [.. some];
        }
        using var memory = File.OpenHandle($"/proc/{process}/mem");
        foreach (var line in File.ReadLines($"/proc/{process}/maps"))
        {
            var fields = line.Split(' ');
            if (!fields[1].StartsWith("rw", StringComparison.Ordinal))
            {
                continue;
            }
            var ends = fields[0].Split('-');
            var from = long.Parse(ends[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var to = long.Parse(ends[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            for (var at = from; at < to; at += _part)
            {
                var start = Math.Max(from, at - Around);
                var count = Read(memory, part, start, to);
                // Each hit belongs to the part in which it starts.
                var first = (int)(at - start);
                var inHeap = fields[^1] == "[heap]";
                foreach (
                    var (needle, place) in Search(part.AsSpan(0, count), first, inHeap, byStart)
                )
                {
                    var name = inHeap ? needle.Name + ", native" : needle.Name;
                    var hit = new MemoryHit(part.AsSpan(0, count), place, start + place);
                    var block = inHeap ? MemoryHit.Block(memory, from, start + place) : "";
                    TestContext.Current.TestOutputHelper?.WriteLine(
                        $"{name}, {hit.Describe(needle)}{Environment.NewLine}  {block}"
                    );
                    found[name] = found.GetValueOrDefault(name) + 1;
                }
            }
        }
        return found;
    }

    private static int Read(
        Microsoft.Win32.SafeHandles.SafeFileHandle memory,
        byte[] part,
        long start,
        long end
    )
    {
        try
        {
            return RandomAccess.Read(
                memory,
                part.AsSpan(0, (int)Math.Min(part.Length, end - start)),
                start
            );
        }
        catch (IOException)
        {
            // A page that is not there, as behind the end of a stack.
            return 0;
        }
    }

    /// <summary>In one pass for all needles: there are hundreds of them, and hundreds of megabytes.</summary>
    /// <param name="memory">The memory.</param>
    /// <param name="first">Where hits start to count.</param>
    /// <param name="inHeap">Whether it is in the heap of the C library.</param>
    /// <param name="needles">By their first two bytes.</param>
    /// <returns>The hits that belong to no owner, with their places.</returns>
    private static List<(Needle Needle, int Place)> Search(
        ReadOnlySpan<byte> memory,
        int first,
        bool inHeap,
        Needle[]?[] needles
    )
    {
        var found = new List<(Needle, int)>();
        var end = Math.Min(first + _part, memory.Length - 1);
        for (var at = first; at < end; at++)
        {
            if (needles[memory[at] | (memory[at + 1] << 8)] is not { } some)
            {
                continue;
            }
            foreach (var needle in some)
            {
                if (
                    memory[at..].StartsWith(needle.Bytes)
                    && !IsOwned(memory, at, inHeap, needle.Owners)
                )
                {
                    found.Add((needle, at));
                }
            }
        }
        return found;
    }

    private static bool IsOwned(ReadOnlySpan<byte> memory, int at, bool inHeap, Owner[] owners)
    {
        foreach (var owner in owners)
        {
            if (owner(memory, at, inHeap))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// What new blocks have left of a freed block that starts with an RSA key in PKCS #8. They cut it at any place, so
    /// the bytes beside a number are no evidence that stays. The place is: blocks start at multiples of 16, so each
    /// number of the key has one place modulo 16. <see cref="IsTold"/> accepts only keys in which no other form has a
    /// number at that place.
    /// </summary>
    /// <remarks>
    /// A number that is whole in front, but without the last byte of its header, is refused at that place too. It is a
    /// copy of the number, unless new blocks ended exactly there.
    /// </remarks>
    /// <param name="document">The key in PKCS #8.</param>
    /// <param name="offset">The place of the needle in it.</param>
    internal static Owner Document(byte[] document, int offset)
    {
        var (content, number, _) = Numbers(document).Last(each => each.Number <= offset);
        return (memory, at, inHeap) =>
            inHeap
            && (at - offset) % _step == 0
            && (!Agrees(memory, at, number) || Agrees(memory, at, content - 1));

        bool Agrees(ReadOnlySpan<byte> memory, int at, int from) =>
            at >= offset - from
            && memory[(at - offset + from)..at].SequenceEqual(document.AsSpan(from, offset - from));
    }

    /// <summary>
    /// Whether each private number of a key has another place modulo 16 than in a block that starts with the number, with
    /// or without a zero in front, or with another form of the key. About one key in five is like that.
    /// </summary>
    /// <param name="document">The key in PKCS #8.</param>
    /// <param name="others">The other forms.</param>
    internal static bool IsTold(byte[] document, params byte[][] others)
    {
        // The first is the modulus, which is not private.
        foreach (var (_, number, end) in Numbers(document).Skip(1))
        {
            // Alone, and alone with a zero in front.
            if (number % _step == 0 || (number - 1) % _step == 0)
            {
                return false;
            }
            foreach (var other in others)
            {
                var place = other.AsSpan().IndexOf(document.AsSpan(number, end - number));
                if (place >= 0 && (number - place) % _step == 0)
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>The numbers of a key but the version and the public exponent, which are too short to search for.</summary>
    /// <returns>Where the content of each starts, where it does without the zero that can be in front, and its end.</returns>
    private static List<(int Content, int Number, int End)> Numbers(byte[] document)
    {
        var outer = new AsnReader(document, AsnEncodingRules.DER).ReadSequence();
        outer.ReadInteger();
        outer.ReadSequence();
        Assert.True(outer.TryReadPrimitiveOctetString(out var inner));
        var fields = new AsnReader(inner, AsnEncodingRules.DER).ReadSequence();
        var numbers = new List<(int, int, int)>();
        while (fields.HasData)
        {
            var content = fields.ReadIntegerBytes();
            if (content.Length > 8)
            {
                Assert.True(document.AsSpan().Overlaps(content.Span, out var start));
                var zero = content.Span[0] == 0 ? 1 : 0;
                numbers.Add((start, start + zero, start + content.Length));
            }
        }
        return numbers;
    }

    /// <summary>A copy in the heap with a text close to it.</summary>
    internal static Owner Beside(byte[] text) =>
        (memory, at, inHeap) =>
        {
            const int distance = 512;
            var start = Math.Max(at - distance, 0);
            var end = Math.Min(at + distance, memory.Length);
            return inHeap && memory[start..end].IndexOf(text) >= 0;
        };

    /// <summary>A copy with these bytes in front.</summary>
    internal static Owner Behind(byte[] before) =>
        (memory, at, _) =>
            at >= before.Length
            && memory.Slice(at - before.Length, before.Length).SequenceEqual(before);

    /// <summary>A copy that is an array of its own, whose length .NET writes in front. BouncyCastle's
    /// <c>KeyParameter</c> has the key in one.</summary>
    internal static Owner Array(int length)
    {
        var before = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(before, length);
        return Behind(before);
    }
}
