namespace QPortico.Core.IO;

/// <summary>The checksum of the chunks of a PNG file: CRC-32 of ISO 3309, as in zip. No protection.</summary>
internal static class Crc32
{
    private static readonly uint[] _table = [.. Enumerable.Range(0, 256).Select(Entry)];

    /// <summary>Returns the checksum of two parts that follow each other.</summary>
    /// <param name="first">The first bytes.</param>
    /// <param name="second">The bytes after them.</param>
    internal static uint Of(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
        ~Add(Add(uint.MaxValue, first), second);

    private static uint Add(uint sum, ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            sum = _table[(byte)(sum ^ value)] ^ (sum >> 8);
        }
        return sum;
    }

    private static uint Entry(int value)
    {
        var entry = (uint)value;
        for (var bit = 0; bit < 8; bit++)
        {
            entry = (entry >> 1) ^ ((entry & 1) * 0xEDB88320);
        }
        return entry;
    }
}
