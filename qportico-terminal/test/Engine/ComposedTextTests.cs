using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

public sealed class ComposedTextTests
{
    /// <summary>
    /// SHA-256 over the class and the parts of each code point. The comparisons below were made with
    /// the table it stands for.
    /// </summary>
    private const string Digest =
        "365a2a0af64f4ac98de844aef77beabebf8da54aafde76276f42a1c40fcae757";

    /// <summary>Marks and letters that change each other, by themselves and in other scripts.</summary>
    private static readonly string[] _parts =
    [
        "e",
        "E",
        "\u00E9",
        "\u1EC7",
        "\u0301",
        "\u0323",
        "\u0302",
        "\u0344",
        "\u0332",
        "\u212B",
        "\u1100",
        "\u1161",
        "\u11A8",
        "\uAC00",
        "\uAC01",
        "\u0915",
        "\u093C",
        "\u0958",
        "\u09C7",
        "\u09BE",
        "\u09CB",
        "\u0F73",
        "\u05E9",
        "\u05BC",
        "\u05C1",
        "\uFB2C",
        "\U0001D158",
        "\U0001D165",
        "\U0001D16E",
        "\U0001D160",
        "\U0002F800",
        "漢",
        " ",
    ];

    [Fact]
    public void The_table_is_the_one_that_was_checked()
    {
        var text = new StringBuilder();
        for (var point = 0; point <= 0x10FFFF; point++)
        {
            var kind = ComposedTable.ClassOf(point);
            if (ComposedTable.TryDecompose(point, out var first, out var second) || kind != 0)
            {
                var whole = ComposedTable.Compose(first, second);
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"{point} {kind} {first} {second} {whole}\n"
                );
            }
        }

        Assert.Equal(
            Digest,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes($"{text}")))
        );
    }

    /// <summary>
    /// The first plane only, because .NET takes its data from the system: newer characters outside it
    /// have parts that an older system does not know.
    /// </summary>
    [Fact]
    public void Every_character_equals_its_parts()
    {
        for (var point = 0; point < 0xFFFE; point++)
        {
            if (
                char.IsSurrogate((char)point)
                || CharUnicodeInfo.GetUnicodeCategory(point) == UnicodeCategory.OtherNotAssigned
            )
            {
                continue;
            }
            Check($"{(char)point}");
            Check($"a{(char)point}\u0301");
        }
    }

    [Fact]
    public void Any_text_equals_its_parts()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        for (var round = 0; round < 20_000; round++)
        {
            Check(string.Concat(random.GetItems(_parts, random.Next(1, 12))), seed);
        }
    }

    /// <summary>
    /// The composed text has the same parts as the text, and is the same for both forms of .NET.
    /// </summary>
    private static void Check(string text, int seed = 0)
    {
        var composed = ComposedText.Compose(text);
        var parts = text.Normalize(NormalizationForm.FormD);
        if (
            composed.Normalize(NormalizationForm.FormD) != parts
            || composed != ComposedText.Compose(parts)
            || composed != ComposedText.Compose(text.Normalize(NormalizationForm.FormC))
            || composed != ComposedText.Compose(composed)
        )
        {
            Assert.Fail(
                $"Seed {seed}: {Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text))}"
            );
        }
    }

    [Theory]
    [InlineData("plain text")]
    [InlineData("\u00E9\u00DF")]
    [InlineData("漢字\uAC01\u0434\U0001F600")]
    [InlineData("x\uD83Dy\uDE00")]
    [InlineData("")]
    public void Most_text_stays_as_it_is(string text) => Assert.Null(ComposedText.Of(text));

    [Fact]
    public void Half_a_character_stays()
    {
        Assert.Equal("\uD83D\u00E9\uDE00", ComposedText.Compose("\uD83De\u0301\uDE00"));
        Assert.Equal("\uD83D\u0301", ComposedText.Compose("\uD83D\u0301"));
    }

    /// <summary>Each composed character knows its place, also when marks changed theirs.</summary>
    [Fact]
    public void Composed_characters_know_where_they_come_from()
    {
        var text = ComposedText.Of("ae\u0301b\U0001F600x\u0301\u0323y")!;

        Assert.Equal("a\u00E9b\U0001F600x\u0323\u0301y", $"{text.Text}");
        Assert.Equal(
            [0..1, 1..3, 3..4, 4..6, 4..6, 6..7, 7..9, 7..9, 9..10],
            Enumerable.Range(0, 9).Select(at => text.Source(at..(at + 1)))
        );
        Assert.Equal(1..4, text.Source(1..3));
        // The second mark goes into the letter, past the first one.
        Assert.Equal(0..3, ComposedText.Of("e\u0332\u0301")!.Source(0..2));
        Assert.Equal(
            [0, 1, 2, 2, 3, 5, 5, 6, 8, 8, 9],
            Enumerable.Range(0, 11).Select(text.IndexOf)
        );
    }

    /// <summary>Marks of a thousand cells in the wrong order; each takes a column of its own.</summary>
    [Fact]
    public void A_long_run_of_marks_is_sorted()
    {
        var run = string.Concat(Enumerable.Repeat("\U0001D165\U0001D16E\u0323\u0301", 10_000));

        var composed = ComposedText.Compose($"a{run}b");

        Assert.Equal(
            $"a{run}b".Normalize(NormalizationForm.FormD),
            composed.Normalize(NormalizationForm.FormD)
        );
    }

    /// <summary>A sign of a pattern and the mark after it stay two characters.</summary>
    [Theory]
    [InlineData("\\w\u0301", "xx\u0301", ".x\u0301...")]
    [InlineData("\\x78\u0301", "xx\u0301", ".x\u0301...")]
    [InlineData("\\u0078\u0301", "xx\u0301", ".x\u0301...")]
    [InlineData("(?<=\u0338|-)x", "-x x", ".x...")]
    [InlineData("e\u0301+", "\u00E9e\u0301e", "\u00E9e\u0301...")]
    [InlineData("[ae\u0301]", "\u00E9e\u0301e", "\u00E9e\u0301...")]
    [InlineData("\u0958+", "\u0915\u093C\u0958\u0915", "\u0915\u093C\u0958...")]
    [InlineData("\\u00E9", "\u00E9e\u0301e", "\u00E9e\u0301...")]
    [InlineData("^.$", "e\u0301", "e\u0301....")]
    public void A_pattern_is_composed_too(string pattern, string output, string marks)
    {
        using var terminal = new TestTerminal(5, 1);
        terminal.Write(output);
        Assert.Equal(
            SearchStart.Ready,
            terminal.Emulator.StartSearch(new TerminalSearch(pattern, IsPattern: true))
        );

        Assert.Equal(marks, terminal.Matches());
    }

    /// <summary>A vowel sign with a column of its own makes one character of two cells.</summary>
    [Theory]
    [InlineData("\u09CB")]
    [InlineData("\u09C7\u09BE")]
    public void One_character_can_take_two_cells(string text)
    {
        using var terminal = new TestTerminal(5, 1);
        terminal.Write("a\u09C7\u09BE\u09CB");
        terminal.Emulator.StartSearch(new TerminalSearch(text));

        Assert.Equal(".\u09C7\u09BE\u09CB.", terminal.Matches());
        Assert.Equal(SearchStatus.Found, terminal.Find());
        Assert.Equal([1, 2], ReferenceSearch.Marked(terminal, TerminalStyle.CurrentMatch));
        Assert.Equal(SearchStatus.Found, terminal.Find());
        Assert.Equal([3], ReferenceSearch.Marked(terminal, TerminalStyle.CurrentMatch));
        terminal.Emulator.StartSearch(new TerminalSearch("\u09C7"));
        Assert.Equal(".....", terminal.Matches());
    }

    /// <summary>The cut is between the two cells of a character, at each place of the line.</summary>
    [Fact]
    public void A_character_is_found_once_across_a_cut()
    {
        for (var before = 0; before < 12; before++)
        {
            using var terminal = new TestTerminal(5, 12, partCells: 10);
            var line =
                new string('a', before) + string.Concat(Enumerable.Repeat("\u09C7\u09BE", 20));
            terminal.Write(line);
            terminal.Emulator.StartSearch(new TerminalSearch("\u09CB"));

            Assert.Equal(40, ReferenceSearch.Marked(terminal, TerminalStyle.Match).Count);
            for (var found = 0; found < 20; found++)
            {
                Assert.Equal(SearchStatus.Found, terminal.Find());
            }
            Assert.Equal(SearchStatus.FoundPastEnd, terminal.Find());
        }
    }

    /// <summary>The terminal keeps 16 marks for each letter; what it does not show is not found.</summary>
    [Fact]
    public void Marks_the_terminal_drops_are_not_searched()
    {
        using var terminal = new TestTerminal(5, 1);
        var marks = new string('\u0332', Clusters.MostMarks);
        terminal.Write($"x{marks}\u0332");

        terminal.Emulator.StartSearch(new TerminalSearch($"x{marks}"));
        Assert.Equal(SearchStatus.Found, terminal.Find());
        terminal.Emulator.StartSearch(new TerminalSearch($"x{marks}\u0332"));
        Assert.Equal(SearchStatus.NotFound, terminal.Find());
    }

    [Fact]
    public void Copied_text_keeps_the_form_of_the_host()
    {
        using var terminal = new TestTerminal(5, 1);
        terminal.Write("e\u0301\u00E9");
        terminal.Emulator.StartSearch(new TerminalSearch("\u00E9"));
        Assert.Equal(SearchStatus.Found, terminal.Find());

        terminal.Emulator.SelectAll();

        Assert.Equal("e\u0301\u00E9", terminal.SelectedText());
    }

    /// <summary>
    /// <c>QPORTICO_UNICODE_DATA</c> names a folder with the files <c>scripts/width-table.py</c> reads.
    /// Run it after the table changed, then update <see cref="Digest"/>.
    /// </summary>
    [Fact]
    public void The_table_equals_a_direct_reading_of_the_unicode_file()
    {
        var folder = Environment.GetEnvironmentVariable("QPORTICO_UNICODE_DATA");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "QPORTICO_UNICODE_DATA is not set");

        foreach (var line in File.ReadLines(Path.Combine(folder!, "UnicodeData.txt")))
        {
            var fields = line.Split(';');
            var point = Hex(fields[0]);
            var parts = fields[5].StartsWith('<')
                ? []
                : fields[5].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Hex).ToArray();
            Assert.Equal(
                parts.Length > 0,
                ComposedTable.TryDecompose(point, out var first, out var second)
            );
            Assert.Equal(
                (parts.ElementAtOrDefault(0), parts.ElementAtOrDefault(1)),
                (first, second)
            );
            var kind = int.Parse(fields[3], CultureInfo.InvariantCulture);
            Assert.Equal(
                kind,
                ComposedTable.ClassOf(point) is var found && found == 255 ? 0 : found
            );
        }

        static int Hex(string text) =>
            int.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }
}
