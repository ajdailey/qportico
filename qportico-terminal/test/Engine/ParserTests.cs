using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

public sealed class ParserTests
{
    /// <summary>Output that ends in each state.</summary>
    private static readonly Dictionary<ParserState, string> _prefixes = new()
    {
        [ParserState.Ground] = "a",
        [ParserState.Escape] = "a\e",
        [ParserState.EscapeIntermediate] = "a\e#",
        [ParserState.EscapeIgnore] = "a\e###",
        [ParserState.ControlEntry] = "a\e[",
        [ParserState.ControlParameter] = "a\e[3;4",
        [ParserState.ControlIntermediate] = "a\e[3 ",
        [ParserState.ControlIgnore] = "a\e[3?",
        [ParserState.SystemCommand] = "a\e]2;b",
        [ParserState.SystemCommandEnd] = "a\e]2;b\e",
        [ParserState.DeviceEntry] = "a\eP",
        [ParserState.DeviceParameter] = "a\eP0;1",
        [ParserState.DeviceIntermediate] = "a\eP$",
        [ParserState.SettingQuery] = "a\eP$qr",
        [ParserState.SettingQueryEnd] = "a\eP$qr\e",
        [ParserState.PictureData] = "a\eP0;1q#1",
        [ParserState.PictureDataEnd] = "a\eP0;1q#1\e",
        [ParserState.IgnoredString] = "a\e_b",
        [ParserState.IgnoredStringEnd] = "a\e_b\e",
    };

    /// <summary>What shows the state after a byte.</summary>
    private static readonly string[] _suffixes =
    [
        "",
        "A",
        "$q1m",
        ":2;3mz",
        "\az",
        "\e\\z",
        "\\z",
        "q~\u0018z",
    ];

    public static readonly TheoryData<string, string> Cases = new()
    {
        // Text and controls.
        { "a\0b\u007Fc\r\n", "text a|control 00|text bc|control 0D|control 0A" },
        { "a\u001Ab\u0018c", "text a\u2426b|control 18|text c" },
        { "é漢\U0001F600\uFFFE", "text é漢\U0001F600\uFFFE" },
        // Escape sequences.
        { "\e7\e(0\e#8\e %G\e\\", "escape 7|escape (0|escape #8|escape  %G|escape \\" },
        { "\e###Ax", "text x" },
        { "ab\e\rEx", "text ab|control 0D|escape E|text x" },
        { "\e\u007FE", "escape E" },
        { "\ekx", "escape k|text x" },
        // Control sequences.
        { "\e[m\e[0m\e[;m\e[5;;7H", "sequence m |sequence m 0|sequence m 0;0|sequence H 5;0;7" },
        {
            "\e[?25;1h\e[>c\e[!p\e[?2026$p",
            "sequence ?h 25;1|sequence >c |sequence !p |sequence ?$p 2026"
        },
        { "\e[4:3;38:2::1:2:3m", "sequence m 4:3;38:2:0:1:2:3" },
        { "\e[:4m\e[4:m", "sequence m 0:4|sequence m 4:0" },
        { "\e[2:3Hx\e[>4:2mx\e[?4:3mx\e[4:3 mx", "text xxxx" },
        { "\e[1?2Cx\e[??7lx\e[ 2Cx\e[2 !\"qx\e[3 ?px", "text xxxxx" },
        { "\e[2\aC\e[\r1Cx", "control 07|sequence C 2|control 0D|sequence C 1|text x" },
        { "\e[3\u007FC", "sequence C 3" },
        // Cancel rules.
        { "\e[31\u0018mx", "text mx" },
        { "\e[31\u001Amx", "text \u2426mx" },
        { "\e[3\e[2Cx", "sequence C 2|text x" },
        { "\e#\e#8", "escape #8" },
        // A character ends a sequence and is shown.
        { "\e[3éCx", "text éCx" },
        { "\eéEx", "text éEx" },
        { "\e[3?éCx", "text éCx" },
        // Strings.
        { "\e]2;a\a\e]2;b\e\\\e]\a", "command BEL 2;a|command ST 2;b|command BEL 0;" },
        { "\e]2;a\n\u007Fb\a", "command BEL controls 2;ab" },
        { "\e]2;a\ecx\e\\", "escape c|text x|escape \\" },
        { "\e]8\n;;u\a\e]8;;u\nv\e\\", "command BEL controls 8;;u|command ST controls 8;;uv" },
        { "\e]2\e]104;\a\e];a\a\e]002;a\a", "command BEL 104;|command BEL 0;a|command BEL 2;a" },
        { "\e]2;a\n\a\e]2;b\a", "command BEL controls 2;a|command BEL 2;b" },
        { "\e]2a;b\a\e]:\a\e] 2;b\a", "command BEL -1;|command BEL -1;|command BEL -1;" },
        { "\e]65535;a\a\e]65536;a\a", "command BEL 65535;a|command BEL -1;" },
        { "\e]18446744073709551618;a\a", "command BEL -1;" },
        { "\e]2;a\e\n\\x", "control 0A|escape \\|text x" },
        { "\e]2;a\e\e\\x", "escape \\|text x" },
        { "\e]2;a\e]2;b\a", "command BEL 2;b" },
        { "\e]2;a\u0018x\a\e]2;b\u001Ax", "text x|control 07|text \u2426x" },
        { "\eP$qm\e\\\eP$q q\e\\x", "query m|query  q|text x" },
        { "\eP$qm\ax\e\\", "query mx" },
        { "\eP$qm\u0018x\eP$qm\e[mx", "text x|sequence m |text x" },
        { "\eP1$qm\e\\\eP?$qm\e\\\eP+q54\e\\\eP$rm\e\\\eP\e\\x", "text x" },
        // C1 controls act neither encoded nor raw.
        { "a\u009B31mb\u0085c\u009D2;x\ad", "text a31mbc2;x|control 07|text d" },
        { "a\u0080\u009F\u00A0b", "text a\u00A0b" },
        { "\e]2;a\u009Cb\a", "command BEL 2;a\u00C2\u009Cb" },
    };

    [Fact]
    public void Every_state_has_a_prefix()
    {
        Assert.Equal(Enum.GetValues<ParserState>(), _prefixes.Keys);
        foreach (var (state, prefix) in _prefixes)
        {
            var parser = new Parser(new Recorder());
            parser.Write(Encoding.UTF8.GetBytes(prefix));
            Assert.Equal(state, parser.State);
        }
    }

    [Fact]
    public void Every_byte_in_every_state_acts_as_the_model_says()
    {
        foreach (var prefix in _prefixes.Values)
        {
            for (var value = 0; value < 256; value++)
            {
                foreach (var suffix in _suffixes)
                {
                    byte[] output =
                    [
                        .. Encoding.UTF8.GetBytes(prefix),
                        (byte)value,
                        .. Encoding.UTF8.GetBytes(suffix),
                    ];
                    Compare(output);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Sequences_give_these_calls(string output, string calls)
    {
        Assert.Equal(calls.Replace('|', '\n'), Recorder.Parse(output));
        Compare(Encoding.UTF8.GetBytes(output));
    }

    [Theory]
    [InlineData("E6BC41", "\uFFFDA")]
    [InlineData("FF41", "\uFFFDA")]
    [InlineData("C08041", "\uFFFD\uFFFDA")]
    [InlineData("EDA08041", "\uFFFD\uFFFD\uFFFDA")]
    [InlineData("F580808041", "\uFFFD\uFFFD\uFFFD\uFFFDA")]
    [InlineData("F09F41", "\uFFFDA")]
    [InlineData("F09FF09F9880", "\uFFFD\U0001F600")]
    [InlineData("F48FBFBFF4908080", "\U0010FFFF\uFFFD\uFFFD\uFFFD\uFFFD")]
    [InlineData("E6BC7F41", "\uFFFDA")]
    [InlineData("E6BC1A41", "\uFFFD\u2426A")]
    [InlineData("41E6BC", "A")]
    [InlineData("419B9C41", "A\uFFFD\uFFFDA")]
    public void Invalid_utf8_gives_one_replacement_per_maximal_subpart(string bytes, string text)
    {
        var output = Convert.FromHexString(bytes);

        Assert.Equal($"text {text}", Recorder.Parse(output));
        CompareCuts(output);
        Compare(output);
    }

    [Theory]
    [InlineData("E6BC0A41", "text \uFFFD\ncontrol 0A\ntext A")]
    [InlineData("E6BC1841", "text \uFFFD\ncontrol 18\ntext A")]
    [InlineData("E6BC1B4541", "text \uFFFD\nescape E\ntext A")]
    public void A_character_cut_by_a_control_is_shown_before_it_acts(string bytes, string calls)
    {
        var output = Convert.FromHexString(bytes);

        Assert.Equal(calls, Recorder.Parse(output));
        CompareCuts(output);
    }

    [Fact]
    public void Output_cut_at_any_byte_gives_the_same_calls()
    {
        foreach (var (output, _) in Cases.Select(row => row.Data))
        {
            CompareCuts(Encoding.UTF8.GetBytes(output));
        }
    }

    [Fact]
    public void Output_sent_byte_by_byte_gives_the_same_calls()
    {
        var output = Encoding.UTF8.GetBytes(string.Concat(Cases.Select(row => row.Data.Item1)));
        var recorder = new Recorder();
        var parser = new Parser(recorder);

        foreach (var value in output)
        {
            Assert.Equal(1, parser.Write([value]));
        }

        Assert.Equal(Recorder.Parse(output), recorder.Calls());
    }

    [Fact]
    public void A_paused_handler_gets_the_rest_from_the_next_write()
    {
        var output = Encoding.UTF8.GetBytes(string.Concat(Cases.Select(row => row.Data.Item1)));
        var recorder = new Recorder { Pause = () => true };
        var parser = new Parser(recorder);

        var writes = 0;
        for (var at = 0; at < output.Length; writes++)
        {
            var read = parser.Write(output.AsSpan(at));
            Assert.InRange(read, 1, output.Length - at);
            at += read;
        }

        Assert.True(writes > Cases.Count);
        Assert.Equal(Recorder.Parse(output), recorder.Calls());
    }

    [Theory]
    [InlineData("ab\n")]
    [InlineData("漢x")]
    [InlineData("\nx")]
    [InlineData("\u001Ax")]
    [InlineData("\eZx")]
    [InlineData("\e[cx")]
    [InlineData("\e]4;1;?\ax")]
    [InlineData("\e]4;1;?\e\\x")]
    [InlineData("\eP$qm\e\\x")]
    [InlineData("LONG\ax")]
    [InlineData("LONG\e\\x")]
    public void A_pause_stops_right_after_the_call_that_asked_for_it(string output)
    {
        output = output.Replace("LONG", "\e]8;;" + new string('a', 9000));
        var bytes = Encoding.UTF8.GetBytes(output);
        var calls = 0;
        var parser = new Parser(new Recorder { Pause = () => ++calls > 0 });

        Assert.Equal(bytes.Length - 1, parser.Write(bytes));
        Assert.Equal(1, calls);
    }

    /// <summary>
    /// The control ends the character held from the last call, and the handler gets U+FFFD before
    /// a byte is read. A result of 0 would leave the caller in a loop.
    /// </summary>
    [Fact]
    public void A_pause_after_a_cut_character_still_reads_a_byte()
    {
        var recorder = new Recorder { Pause = () => true };
        var parser = new Parser(recorder);

        Assert.Equal(2, parser.Write([0xE6, 0xBC]));
        Assert.Equal(1, parser.Write("\nx"u8));

        Assert.Equal("text \uFFFD\ncontrol 0A", recorder.Calls());
    }

    [Theory]
    [InlineData("\e]4;1;?\aZ", "text \uFFFD")]
    [InlineData("\eP$qm\e\\Z", "text \uFFFD")]
    [InlineData("\e[cZ", "text \uFFFD")]
    [InlineData("\u0018\eZ", "text \uFFFD\ncontrol 18")]
    [InlineData("abc", "text \uFFFDa")]
    [InlineData("é", "text \uFFFD")]
    [InlineData("\u001A\eZ", "text \uFFFD\u2426")]
    public void A_pause_after_a_cut_character_gives_no_later_sequence(string rest, string calls)
    {
        var output = Encoding.UTF8.GetBytes(rest);
        foreach (var whole in new[] { false, true })
        {
            var recorder = new Recorder { Pause = () => true };
            var parser = new Parser(recorder);
            parser.Write([0xE6, 0xBC]);

            Assert.Equal(1, parser.Write(output));
            for (var at = 1; whole && at < output.Length; )
            {
                at += parser.Write(output.AsSpan(at));
            }

            var expected = whole ? Recorder.Parse([0xE6, 0xBC, .. output]) : calls;
            Assert.Equal(expected, recorder.Calls());
        }
    }

    [Theory]
    [InlineData("a\e]2;b", 3)]
    [InlineData("\e]", 0)]
    [InlineData("\e_a\n\u007Fé\e", 6)]
    [InlineData("\eP$qm", 3)]
    [InlineData("\eX\e\\\e^ab", 2)]
    [InlineData("\e]2;b\a", null)]
    [InlineData("\e_a\e\\bc", null)]
    [InlineData("\e_a\u0018bc", null)]
    [InlineData("\e_a\e[", null)]
    [InlineData("\e[1", null)]
    [InlineData("\e[1?", null)]
    public void An_open_string_is_reported_with_the_bytes_it_took(string output, int? swallowed)
    {
        var bytes = Encoding.UTF8.GetBytes(output);
        for (var size = 1; size <= bytes.Length; size++)
        {
            var parser = new Parser(new Recorder());
            foreach (var piece in bytes.Chunk(size))
            {
                parser.Write(piece);
            }
            Assert.Equal(swallowed.HasValue, parser.InString);
            Assert.Equal(swallowed ?? 0, parser.SwallowedBytes);
        }
    }

    [Fact]
    public void An_open_string_never_ends_by_itself()
    {
        var recorder = new Recorder();
        var parser = new Parser(recorder);
        var line = Encoding.ASCII.GetBytes("$ make\r\nerror: failed\r\n");
        parser.Write("\e_"u8);

        for (var i = 0; i < 10_000; i++)
        {
            parser.Write(line);
        }

        Assert.Equal(10_000 * line.Length, parser.SwallowedBytes);
        Assert.Equal("", recorder.Calls());
    }

    [Fact]
    public void A_handler_that_calls_the_parser_is_refused()
    {
        Parser? parser = null;
        parser = new Parser(new Recorder { Pause = () => parser!.Write("x"u8) > 0 });

        var refused = Assert.Throws<InvalidOperationException>(() => parser.Write("a"u8));

        Assert.Equal("A handler must not call the parser", refused.Message);
    }

    [Fact]
    public void A_parser_whose_handler_threw_refuses_more_output()
    {
        var recorder = new Recorder { Pause = () => throw new TimeoutException() };
        var parser = new Parser(recorder);
        Assert.Throws<TimeoutException>(() => parser.Write("a"u8));

        for (var i = 0; i < 2; i++)
        {
            var refused = Assert.Throws<InvalidOperationException>(() => parser.Write("b"u8));
            Assert.Equal("The handler threw in an earlier write", refused.Message);
        }

        Assert.Equal("text a", recorder.Calls());
    }

    [Fact]
    public void Parsers_share_no_state()
    {
        var outputs = Cases.Select(row => Encoding.UTF8.GetBytes(row.Data.Item1)).ToArray();
        var recorders = outputs.Select(_ => new Recorder()).ToArray();
        var parsers = recorders.Select(recorder => new Parser(recorder)).ToArray();

        for (var at = 0; at < outputs.Max(output => output.Length); at++)
        {
            for (var i = 0; i < outputs.Length; i++)
            {
                parsers[i]
                    .Write(
                        outputs[i]
                            .AsSpan(
                                Math.Min(at, outputs[i].Length)..Math.Min(at + 1, outputs[i].Length)
                            )
                    );
            }
        }

        Assert.All(outputs.Zip(recorders), pair =>
            Assert.Equal(Recorder.Parse(pair.First), pair.Second.Calls())
        );
    }

    /// <summary>
    /// Every output of four of these bytes after ESC, byte by byte and whole, with a pause after
    /// each call. CAN ends each one, so that one parser can read many.
    /// </summary>
    [Fact]
    public void Every_short_output_gives_the_calls_of_the_model()
    {
        byte[] active = [.. "\e[]P$q\\\a\u0018\u001A\n\u007F;:?1m"u8, 0xC2, 0x9B, 0xE6, 0xF0];
        byte[] ends =
        [
            .. active.SelectMany(third =>
                active.SelectMany(fourth => new[] { third, fourth, (byte)'x', (byte)0x18 })
            ),
        ];
        foreach (var first in active)
        {
            foreach (var second in active)
            {
                byte[] output =
                [
                    .. ends.Chunk(4).SelectMany(end => (byte[])[0x1B, first, second, .. end]),
                ];
                var expected = Model.Parse(output);
                foreach (var size in new[] { 1, 7 })
                {
                    var recorder = new Recorder { Pause = () => true };
                    var parser = new Parser(recorder);
                    for (var at = 0; at < output.Length; )
                    {
                        at += parser.Write(output.AsSpan(at, size - at % size));
                    }
                    if (expected != recorder.Calls())
                    {
                        Assert.Fail(
                            $"ESC {first:X2} {second:X2}, {size} bytes per write\n"
                                + Difference(expected, recorder.Calls())
                        );
                    }
                }
            }
        }
    }

    private static string Difference(string expected, string actual)
    {
        var (left, right) = (expected.Split('\n'), actual.Split('\n'));
        var at = left.Zip(right).TakeWhile(pair => pair.First == pair.Second).Count();
        var start = Math.Max(at - 3, 0);
        return $"{string.Join('\n', left.Skip(start).Take(6))}\nactual\n"
            + string.Join('\n', right.Skip(start).Take(6));
    }

    /// <summary>Compares the parser with the model.</summary>
    internal static void Compare(byte[] output)
    {
        var (expected, actual) = (Model.Parse(output), Recorder.Parse(output));
        if (expected != actual)
        {
            Assert.Fail($"{Convert.ToHexString(output)}\nexpected\n{expected}\nactual\n{actual}");
        }
    }

    private static void CompareCuts(byte[] output)
    {
        var expected = Recorder.Parse(output);
        for (var cut = 1; cut < output.Length; cut++)
        {
            var recorder = new Recorder();
            var parser = new Parser(recorder);
            Assert.Equal(cut, parser.Write(output.AsSpan(0, cut)));
            Assert.Equal(output.Length - cut, parser.Write(output.AsSpan(cut)));
            Assert.Equal(expected, recorder.Calls());
        }
    }
}
