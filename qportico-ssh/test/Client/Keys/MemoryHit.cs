using System.Globalization;
using Microsoft.Win32.SafeHandles;

namespace QPortico.Ssh.Tests.Client.Keys;

/// <summary>Bytes that a needle is a part of: a whole key in one encoding.</summary>
/// <param name="Name">What they are.</param>
/// <param name="Bytes">The bytes.</param>
internal sealed record Form(string Name, byte[] Bytes);

/// <summary>Tells about a copy that no owner takes what is needed to find its owner. The keys are mock keys.</summary>
/// <param name="memory">The memory around the hit.</param>
/// <param name="at">The place of the hit in it.</param>
/// <param name="address">The address of the hit.</param>
internal readonly ref struct MemoryHit(ReadOnlySpan<byte> memory, int at, long address)
{
    private const int _shown = 32;

    /// <summary>In front of the content of a block of glibc: the size of the block in front, and its own.</summary>
    private const int _blockHeader = 2 * sizeof(long);

    /// <summary>The lowest bits of a size are flags.</summary>
    private const long _flags = 7;

    private readonly ReadOnlySpan<byte> _memory = memory;

    /// <summary>The place, the bytes around it, and how much of each form is there.</summary>
    internal string Describe(Needle needle)
    {
        var from = Math.Max(at - _shown, 0);
        var around = _memory[from..Math.Min(at + needle.Bytes.Length + _shown, _memory.Length)];
        var text =
            $"address modulo 16: {address % 16}, {at - from} bytes in: {Convert.ToHexString(around)}";
        foreach (var form in needle.Forms)
        {
            for (var place = 0; ; place++)
            {
                var next = form.Bytes.AsSpan(place).IndexOf(needle.Bytes);
                if (next < 0)
                {
                    break;
                }
                place += next;
                text += Environment.NewLine + "  " + Compare(form, place, needle.Bytes.Length);
            }
        }
        return text;
    }

    private string Compare(Form form, int place, int length)
    {
        ReadOnlySpan<byte> bytes = form.Bytes;
        var behind = _memory[at..].CommonPrefixLength(bytes[place..]) - length;
        var front = 0;
        while (front < Math.Min(place, at) && _memory[at - front - 1] == bytes[place - front - 1])
        {
            front++;
        }
        var same = 0;
        for (var i = Math.Max(place - at, 0); i < bytes.Length; i++)
        {
            var there = at - place + i;
            same += there < _memory.Length && _memory[there] == bytes[i] ? 1 : 0;
        }
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{form.Name}: {front} of {place} bytes in front agree, {behind} of {bytes.Length - place - length} behind, {same} of {bytes.Length} in all"
        );
    }

    /// <summary>
    /// The block of the C library that an address is in, and the one in front. The blocks of a heap follow one
    /// another, so the way there starts at the first.
    /// </summary>
    /// <param name="memory">The memory of the process.</param>
    /// <param name="heap">Where the heap starts.</param>
    /// <param name="address">The address.</param>
    internal static string Block(SafeFileHandle memory, long heap, long address)
    {
        var header = new byte[_blockHeader];
        var (block, front) = (heap, 0L);
        while (true)
        {
            if (RandomAccess.Read(memory, header, block) != header.Length)
            {
                return "no block";
            }
            var size = BitConverter.ToInt64(header, sizeof(long));
            var whole = size & ~_flags;
            if (whole < 2 * _blockHeader || block + whole <= block)
            {
                return "no block: a size on the way is wrong";
            }
            if (address < block + whole)
            {
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"block: size field {size:X}, {address - block - _blockHeader} bytes in, size field in front {front:X}"
                );
            }
            (block, front) = (block + whole, size);
        }
    }
}
