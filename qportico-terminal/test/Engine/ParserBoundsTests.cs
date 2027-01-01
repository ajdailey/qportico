using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Each limit one below, at and above. The numbers are the documented ones.</summary>
public sealed class ParserBoundsTests
{
    [Theory]
    [InlineData(1023, true)]
    [InlineData(1024, true)]
    [InlineData(1025, false)]
    [InlineData(5000, false)]
    public void A_control_sequence_acts_up_to_1024_bytes(int length, bool acts)
    {
        // ESC, [ and the final byte leave the rest for digits, or for the marker or intermediate.
        var digits = new string('0', length - 4);

        Assert.Equal(acts ? "sequence m 1\ntext x" : "text x", Parse($"\e[{digits}1mx"));
        Assert.Equal(acts ? "sequence ?h 1\ntext x" : "text x", Parse($"\e[?{digits[1..]}1hx"));
        Assert.Equal(acts ? "sequence  q 1\ntext x" : "text x", Parse($"\e[{digits[1..]}1 qx"));
        Assert.Equal(acts ? 2 : 1, Parse($"\e[{digits};mx").Split('\n').Length);
        Assert.Equal(acts ? 2 : 1, Parse($"\e[{new string(';', length - 3)}mx").Split('\n').Length);
    }

    [Theory]
    [InlineData(1023, true)]
    [InlineData(1024, true)]
    [InlineData(1025, false)]
    [InlineData(5000, false)]
    public void The_start_of_a_picture_has_up_to_1024_bytes(int length, bool acts)
    {
        // ESC, P and q leave the rest for digits.
        var digits = new string('0', length - 3);

        Assert.Equal(acts ? "picture 0 ~ ends\ntext x" : "text x", Parse($"\eP{digits}q~\e\\x"));
    }

    [Fact]
    public void Controls_inside_a_sequence_do_not_count_as_its_length()
    {
        var calls = Parse($"\e[1{new string('\u007F', 2000)}{new string('\0', 2000)}m");

        Assert.EndsWith("\nsequence m 1", calls, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sequence_that_is_too_long_still_executes_controls_and_ends_at_its_final_byte() =>
        Assert.Equal(
            "control 07\ntext m\nsequence m 2",
            Parse($"\e[{new string('1', 3000)}\a;1?:mm\e[2m")
        );

    /// <summary>xterm 398 acts on the last of 5,000 parameters, so none may be dropped.</summary>
    [Theory]
    [InlineData(1021)]
    [InlineData(1022)]
    public void Every_parameter_that_fits_the_sequence_is_kept(int count)
    {
        var omitted = Enumerable.Repeat("0", count - 1);

        // Without digits a separator per byte gives the most values.
        Assert.Equal(
            $"sequence m {string.Join(';', omitted)};0",
            Parse($"\e[{new string(';', count - 1)}m")
        );
        Assert.Equal(
            $"sequence m {string.Join(':', omitted)}:0",
            Parse($"\e[{new string(':', count - 1)}m")
        );
    }

    [Fact]
    public void A_color_or_group_after_many_parameters_is_whole()
    {
        var before = string.Concat(Enumerable.Repeat("1;", 200));

        Assert.Equal($"sequence m {before}38;5;15", Parse($"\e[{before}38;5;15m"));
        Assert.Equal($"sequence m {before}4:0;7", Parse($"\e[{before}4:0;7m"));
    }

    [Fact]
    public void A_late_colon_still_refuses_a_sequence_other_than_sgr() =>
        Assert.Equal("text x", Parse($"\e[{new string(';', 40)}1:2Hx"));

    [Theory]
    [InlineData("65534", 65534)]
    [InlineData("65535", 65535)]
    [InlineData("65536", 65535)]
    [InlineData("99999999999999999999", 65535)]
    [InlineData("0000000000000000000007", 7)]
    public void A_parameter_is_at_most_65535(string given, int kept) =>
        Assert.Equal($"sequence m {kept};{kept}:{kept}", Parse($"\e[{given};{given}:{given}m"));

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(3000, false)]
    public void Two_intermediates_are_accepted(int count, bool acts)
    {
        var given = string.Concat(Enumerable.Repeat("!\"#$", count))[..count];

        Assert.Equal(acts ? $"escape {given}8\ntext x" : "text x", Parse($"\e{given}8x"));
        Assert.Equal(acts ? $"sequence {given}p 1\ntext x" : "text x", Parse($"\e[1{given}px"));
    }

    [Theory]
    [InlineData(8191, true)]
    [InlineData(8192, true)]
    [InlineData(8193, false)]
    [InlineData(100_000, false)]
    public void A_string_acts_up_to_8192_bytes(int length, bool acts)
    {
        var letters = Enumerable.Range(0, length - 2).Select(i => (char)('a' + i % 26));
        var data = $"2;{string.Concat(letters)}";

        foreach (var cut in new[] { 0, 1, length / 2, length - 1 })
        {
            // C0 controls and DEL are not part of the string.
            var given = $"{data[..cut]}\n\u007F{data[cut..]}";
            Assert.Equal(
                acts ? $"command BEL controls {data}" : "long command 2",
                Parse($"\e]{given}\a")
            );
            Assert.Equal(
                acts ? $"command ST controls {data}" : "long command 2",
                Parse($"\e]{given}\e\\")
            );
            Assert.Equal(acts ? $"query {data}" : "", Parse($"\eP$q{given}\e\\"));
        }
        Assert.Equal("command BEL 2;b\nquery m", Parse($"\e]{data}\u0018\e]2;b\a\eP$qm\e\\"));
    }

    [Fact]
    public void A_string_that_was_too_long_does_not_affect_the_next()
    {
        var data = new string('a', 9000);

        Assert.Equal(
            "long command -1\ncommand ST 2;b\nquery m\ntext x",
            Parse($"\e]{data}\a\e]2;b\e\\\eP$q{data}\e\\\eP$qm\e\\x")
        );
    }

    [Fact]
    public void The_number_of_a_long_string_is_read_from_all_that_is_kept()
    {
        var zeros = new string('0', 8190);

        Assert.Equal("long command 8", Parse($"\e]{zeros[..5]}\n{zeros[5..]}8;;u\a"));
        Assert.Equal("long command -1", Parse($"\e]{zeros}08;;u\a"));
        Assert.Equal("long command -1", Parse($"\e]{zeros}008;;u\a"));
    }

    [Fact]
    public void The_number_of_a_long_string_does_not_depend_on_the_cuts()
    {
        var output = Encoding.ASCII.GetBytes(
            $"\e]8;;{string.Concat(Enumerable.Range(0, 3000).Select(i => $"{i} "))}\a"
        );
        var expected = Recorder.Parse(output);
        Assert.Equal("long command 8", expected);

        foreach (var size in new[] { 1, 7, 4096, 8191, 8192, 8193 })
        {
            var recorder = new Recorder();
            var parser = new Parser(recorder);
            foreach (var piece in output.Chunk(size))
            {
                parser.Write(piece);
            }
            Assert.Equal(expected, recorder.Calls());
        }
    }

    [Theory]
    [InlineData(1023, new[] { 1023 })]
    [InlineData(1024, new[] { 1024 })]
    [InlineData(1025, new[] { 1024, 1 })]
    [InlineData(2500, new[] { 1024, 1024, 452 })]
    public void A_run_of_text_has_at_most_1024_characters(int length, int[] runs)
    {
        var recorder = new Recorder();

        new Parser(recorder).Write(Encoding.ASCII.GetBytes(new string('a', length)));

        Assert.Equal(runs, recorder.Runs);
    }

    /// <summary>
    /// Counts what each step may look at, because a step that scans all the rest gives the same
    /// calls and only takes longer.
    /// </summary>
    [Theory]
    [InlineData("", "a\n")]
    [InlineData("", "é")]
    [InlineData("", "\e[1m")]
    [InlineData("\e]", "a\0")]
    [InlineData("\e[", "1\0")]
    public void Work_grows_no_faster_than_the_output(string start, string repeated)
    {
        var output = Encoding.UTF8.GetBytes(
            start + string.Concat(Enumerable.Repeat(repeated, 100_000))
        );
        var recorder = new Recorder();
        var parser = new Parser(recorder);

        parser.Write(output);

        Assert.InRange(parser.OfferedBytes, 1, 1024L * output.Length);
    }

    private static string Parse(string output)
    {
        ParserTests.Compare(Encoding.UTF8.GetBytes(output));
        return Recorder.Parse(output);
    }
}
