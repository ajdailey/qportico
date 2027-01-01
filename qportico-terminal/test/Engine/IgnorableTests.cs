using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Characters that show nothing do not split a word for a search.</summary>
public sealed class IgnorableTests
{
    /// <summary>SHA-256 over the ignorable code points, one in each line.</summary>
    private const string Digest =
        "c30ffb403ce1db1ee98ac8108b994ca014acb565c6d288816dba331eae5f4b24";

    private static TestTerminal Create(string output) =>
        new TestTerminal(columns: 20, rows: 1).Write(output);

    [Fact]
    public void The_table_is_the_one_checked_against_the_unicode_file() =>
        Assert.Equal(
            Digest,
            Hash(Enumerable.Range(0, 0x110000).Where(point => IgnorableTable.Contains(point)))
        );

    /// <summary>As <see cref="WidthTableTests"/>, with <c>DerivedCoreProperties.txt</c>.</summary>
    [Fact]
    public void The_table_equals_a_direct_reading_of_the_unicode_file()
    {
        var folder = Environment.GetEnvironmentVariable("QPORTICO_UNICODE_DATA");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "QPORTICO_UNICODE_DATA is not set");

        var points = File.ReadLines(Path.Combine(folder!, "DerivedCoreProperties.txt"))
            .Where(line =>
                line.Contains("; Default_Ignorable_Code_Point ", StringComparison.Ordinal)
            )
            .Select(line => line[..line.IndexOf(';', StringComparison.Ordinal)].Trim().Split(".."))
            .SelectMany(range =>
                Enumerable.Range(Hex(range[0]), Hex(range[^1]) - Hex(range[0]) + 1)
            );

        Assert.Equal(Digest, Hash(points.Order()));
    }

    [Theory]
    [InlineData("\u200C")]
    [InlineData("\u200D")]
    [InlineData("\u034F")]
    [InlineData("\u17B4")]
    [InlineData("\u180B")]
    [InlineData("\u3164")]
    [InlineData("\uFFA0")]
    [InlineData("\u1160")]
    [InlineData("\uFE0F")]
    [InlineData("\U000E0100")]
    [InlineData("\u200D\uFE0F\u034F")]
    [InlineData("\u00AD")]
    [InlineData("\u115F")]
    public void A_word_is_found_across_marks_that_show_nothing(string mark)
    {
        var output = $"-pass{mark}word-";
        using var terminal = Create(output);
        foreach (
            var search in new TerminalSearch[]
            {
                new("password"),
                new("PASSWORD", WholeWord: true),
                new("s+w", IsPattern: true),
                new($"pas{mark}sword"),
                new($"s{mark}s{mark}w.r", IsPattern: true),
            }
        )
        {
            Assert.Equal(SearchStart.Ready, terminal.Emulator.StartSearch(search));
            Assert.Equal(SearchStatus.Found, terminal.Find());
            Assert.StartsWith(".", terminal.Matches(), StringComparison.Ordinal);
        }

        terminal.Emulator.SelectAll();
        Assert.Equal(output, terminal.SelectedText());
    }

    /// <summary>The mark would keep the letter and its accent apart.</summary>
    [Fact]
    public void A_letter_and_its_accent_join_across_a_mark()
    {
        using var terminal = Create("e\u034F\u0301x");

        terminal.Emulator.StartSearch(new TerminalSearch("\u00E9"));

        Assert.Equal(SearchStatus.Found, terminal.Find());
    }

    [Theory]
    [InlineData("\u200D", false, SearchStart.Empty)]
    [InlineData("\u200D\uFE0F", true, SearchStart.Empty)]
    [InlineData("\u200Da", false, SearchStart.Ready)]
    [InlineData("\uD83D", false, SearchStart.Ready)]
    public void Words_that_show_nothing_are_none(string text, bool isPattern, SearchStart start)
    {
        using var terminal = Create("a");

        Assert.Equal(
            start,
            terminal.Emulator.StartSearch(new TerminalSearch(text, IsPattern: isPattern))
        );
    }

    /// <summary>What an escape stands for stays: the mark is no part of it.</summary>
    [Theory]
    [InlineData("\\d\u200D+", "x12y", ".12.")]
    [InlineData("x\u200D(?=1)", "x12x", "x...")]
    public void A_mark_in_a_pattern_changes_no_sign(string pattern, string output, string matches)
    {
        using var terminal = Create(output);

        terminal.Emulator.StartSearch(new TerminalSearch(pattern, IsPattern: true));

        Assert.Equal(matches, terminal.Matches()[..matches.Length]);
    }

    private static string Hash(IEnumerable<int> points) =>
        Convert.ToHexStringLower(
            SHA256.HashData(Encoding.ASCII.GetBytes(string.Join('\n', points)))
        );

    private static int Hex(string text) =>
        int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
