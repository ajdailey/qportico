using System.Globalization;
using System.Security.Cryptography;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

public sealed class WidthTableTests
{
    /// <summary>
    /// SHA-256 over one byte for each code point from 0 to U+10FFFF, taken from
    /// <see cref="Read"/>, not from the table.
    /// </summary>
    private const string Digest =
        "35b376d74bcb25dafd87899dedc9e4577f56818e7a7a09fcd3ffaa48f4344458";

    [Fact]
    public void The_table_is_the_one_checked_against_the_unicode_files() =>
        Assert.Equal(Digest, Hash(point => WidthTable.Of(point)));

    /// <summary>
    /// <c>QPORTICO_UNICODE_DATA</c> names a folder with the files <c>scripts/width-table.py</c>
    /// reads. Run it after the table changed, then update <see cref="Digest"/>.
    /// </summary>
    [Fact]
    public void The_table_equals_a_direct_reading_of_the_unicode_files()
    {
        var folder = Environment.GetEnvironmentVariable("QPORTICO_UNICODE_DATA");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "QPORTICO_UNICODE_DATA is not set");

        var expected = Read(folder!);

        for (var point = 0; point < expected.Length; point++)
        {
            if (expected[point] != WidthTable.Of(point))
            {
                Assert.Fail($"U+{point:X4}: {WidthTable.Of(point)}, not {expected[point]}");
            }
        }
        Assert.Equal(Digest, Hash(point => expected[point]));
    }

    /// <summary>.NET has its own copy of the categories, at times of an older Unicode version.</summary>
    [Fact]
    public void Marks_and_format_characters_take_no_column()
    {
        for (var point = 0xA0; point <= 0x10FFFF; point++)
        {
            var zero =
                CharUnicodeInfo.GetUnicodeCategory(point)
                is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.EnclosingMark
                    or UnicodeCategory.Format;
            if (zero && !TakesOneColumn(point) && WidthTable.Of(point) != 0)
            {
                Assert.Fail($"U+{point:X4}");
            }
        }
    }

    [Theory]
    [InlineData(1, new[] { 0x20, 0x7E, 0xA0, 0xAD, 0xB1, 0xE9, 0x378, 0x600, 0x93F, 0x110BD })]
    [InlineData(1, new[] { 0x2028, 0x2500, 0x3248, 0xE0A0, 0xFFFD, 0xFFC2, 0x1F1E9, 0x10FFFF })]
    [InlineData(0, new[] { 0x300, 0x483, 0x488, 0x1160, 0x11FF, 0xD7B0, 0xD7FB, 0x200B, 0x200D })]
    [InlineData(0, new[] { 0x202E, 0x2066, 0x3164, 0xFE0F, 0xFEFF, 0xFFA0, 0xE0041, 0xE0100 })]
    [InlineData(2, new[] { 0x1100, 0x115F, 0x2630, 0x3000, 0x4DC0, 0x4E00, 0x9FFF, 0xAC00 })]
    [InlineData(2, new[] { 0xD7A3, 0xFF01, 0x1D360, 0x1F600, 0x1F3FD, 0x20000, 0x2FFFD, 0x3FFFD })]
    public void Single_characters_have_this_width(int width, int[] points) =>
        Assert.All(points, point => Assert.Equal(width, WidthTable.Of(point)));

    private static string Hash(Func<int, int> width) =>
        Convert.ToHexStringLower(
            SHA256.HashData([.. Enumerable.Range(0, 0x110000).Select(point => (byte)width(point))])
        );

    /// <summary>Soft hyphen and the characters that enclose the digits after them.</summary>
    private static bool TakesOneColumn(int point) =>
        point
            is 0xAD
                or (>= 0x600 and <= 0x605)
                or 0x6DD
                or 0x70F
                or 0x890
                or 0x891
                or 0x8E2
                or 0x110BD
                or 0x110CD;

    /// <summary>Applies the rules in <c>README.md</c> to one code point at a time.</summary>
    private static int[] Read(string folder)
    {
        var (categories, names) = (new string?[0x110000], new string?[0x110000]);
        (int Point, string Name)? open = null;
        foreach (var line in File.ReadLines(Path.Combine(folder, "UnicodeData.txt")))
        {
            var fields = line.Split(';');
            var (point, name) = (Hex(fields[0]), fields[1]);
            var from = name.EndsWith("Last>", StringComparison.Ordinal) ? open!.Value.Point : point;
            open = (point, name);
            for (var i = from; i <= point; i++)
            {
                (categories[i], names[i]) = (fields[2], name);
            }
        }
        var wide = Points(folder, "EastAsianWidth.txt", "W", "F");
        var prepended = Points(folder, "PropList.txt", "Prepended_Concatenation_Mark");
        return [.. Enumerable.Range(0, 0x110000).Select(Width)];

        int Width(int point)
        {
            var name = names[point] ?? "";
            if (name == "SOFT HYPHEN" || prepended.Contains(point))
            {
                return 1;
            }
            if (
                categories[point] is "Mn" or "Me" or "Cf"
                || name.StartsWith("HANGUL JUNGSEONG ", StringComparison.Ordinal)
                || name.StartsWith("HANGUL JONGSEONG ", StringComparison.Ordinal)
                || name is "HANGUL FILLER" or "HALFWIDTH HANGUL FILLER"
            )
            {
                return 0;
            }
            return wide.Contains(point) ? 2 : 1;
        }
    }

    private static HashSet<int> Points(string folder, string file, params string[] values) =>
        [
            .. File.ReadLines(Path.Combine(folder, file))
                .Select(line => line.Split('#')[0].Split(';', StringSplitOptions.TrimEntries))
                .Where(fields => fields.Length == 2 && values.Contains(fields[1]))
                .Select(fields => fields[0].Split(".."))
                .SelectMany(range =>
                    Enumerable.Range(Hex(range[0]), Hex(range[^1]) - Hex(range[0]) + 1)
                ),
        ];

    private static int Hex(string text) =>
        int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
