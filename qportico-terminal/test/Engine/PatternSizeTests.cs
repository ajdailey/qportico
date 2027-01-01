using System.Text.RegularExpressions;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

public sealed class PatternSizeTests
{
    private const int TooLarge = PatternSize.Largest + 1;

    /// <summary>Parts that are easy to misread, each a single one.</summary>
    private static readonly string[] _parts =
    [
        "a",
        ".",
        "\\w",
        "\\(",
        "\\[",
        "\\{",
        "[a-z]",
        "[()]",
        "[^)(]",
        "[]a]",
        "[^]a]",
        "[[]",
        "[\\]a]",
        "[{3}]",
        "[a-z-[aeiou]]",
        "[a-z-[(]]",
        "[+--[b]",
        "[a\\-[b]",
        "\\c[",
        "\\u007B",
        "\\p{L}",
    ];

    [Theory]
    [InlineData("a", 1)]
    [InlineData("abc", 3)]
    [InlineData("a|b", 3)]
    [InlineData("a?b*c+", 3)]
    [InlineData("(a?b?){3}", 9)]
    [InlineData("a{3}", 3)]
    [InlineData("a{2,5}b", 6)]
    [InlineData("a{2,}", 2)]
    [InlineData("a{0}", 1)]
    [InlineData("a{,5}", 5)]
    [InlineData("a{x}", 4)]
    [InlineData("(ab){3}", 9)]
    [InlineData("((a{2}){3}){4}", 40)]
    [InlineData("[a-z]{3}", 3)]
    [InlineData("\\d{3}", 3)]
    [InlineData("(ab)(?#x){9}", 27)]
    [InlineData("(ab) {9}", 28)]
    [InlineData("a{500}", 500)]
    [InlineData("a{501}", TooLarge)]
    [InlineData("a{99999999999999999999}", TooLarge)]
    [InlineData("((a{99}){99}){99}", TooLarge)]
    [InlineData("[a-[]b]]", TooLarge)]
    [InlineData("[a-[^]b]]", TooLarge)]
    [InlineData("a)", 2)]
    [InlineData("(((a", 4)]
    [InlineData("[a", 1)]
    [InlineData("a\\", 2)]
    [InlineData("\\c", 1)]
    [InlineData("(?#", 0)]
    [InlineData("a{", 2)]
    public void The_size_counts_repetitions(string pattern, int size) =>
        Assert.Equal(size, PatternSize.Of(pattern));

    /// <summary>
    /// Builds patterns whose size is known. An estimate below it would let a pattern through that
    /// .NET cannot finish.
    /// </summary>
    [Fact]
    public void The_size_is_never_too_low()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var round = 0; round < 20_000; round++)
        {
            var isFree = random.Next(3) == 0;
            var (pattern, size) = Build(random, 3, isFree);
            pattern = isFree ? "(?x)" + pattern : pattern;
            // Shows that .NET reads it as built here. This engine does not expand repetitions.
            _ = new Regex(pattern, RegexOptions.None, TestSettings.Bound);

            Assert.True(
                PatternSize.Of(pattern) >= Math.Min(size, TooLarge),
                $"Seed {TestSettings.FuzzSeed}, {pattern}: {PatternSize.Of(pattern)}, not {size}"
            );
        }
    }

    private static (string Pattern, long Size) Build(SeededRandom random, int depth, bool isFree)
    {
        var (pattern, size) = ("", 0L);
        for (var parts = random.Next(1, 4); parts > 0; parts--)
        {
            var (part, partSize) =
                depth > 0 && random.Next(2) == 0
                    ? Build(random, depth - 1, isFree)
                    : (_parts[random.Next(_parts.Length)], 1);
            if (part.Length > 0 && !_parts.Contains(part))
            {
                part = $"({(random.Next(2) == 0 ? "?:" : "")}{part})";
            }
            pattern += part;
            var gap = random.Next(6) switch
            {
                0 => "(?#[)",
                1 when isFree => "  ",
                _ => "",
            };
            var count = random.Next(1, 9);
            switch (random.Next(5))
            {
                case 0:
                    pattern += $"{gap}{{{count}}}";
                    partSize *= count;
                    break;
                case 1:
                    pattern += $"{gap}{{{random.Next(count + 1)},{count}}}?";
                    partSize *= count;
                    break;
                case 2:
                    pattern += $"{gap}{{{count},}}";
                    partSize *= count;
                    break;
                case 3:
                    pattern += "|";
                    break;
            }
            size += partSize;
        }
        return (pattern, size);
    }
}
