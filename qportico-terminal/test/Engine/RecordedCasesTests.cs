using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Compares the screen and the answers with recordings of xterm 398. A difference is wanted only
/// when it is listed here or in <see cref="RecordedDeviations"/>, with the result to expect instead.
/// </summary>
public sealed partial class RecordedCasesTests
{
    /// <summary>The cases that differ: the cursor and the first rows, without blanks at the end.</summary>
    private static readonly Dictionary<string, (int, int, string)> _deviations = new()
    {
        // C1 controls have no effect.
        ["raw 9B in utf8"] = (1, 7, "a\uFFFD31mb"),
        ["C2 9B in utf8"] = (1, 6, "a31mb"),
        ["C2 85 in utf8"] = (1, 3, "ab"),
        ["raw 85 in utf8"] = (1, 4, "a\uFFFDb"),
        ["ESC % @ then raw 85"] = (1, 4, "a\uFFFDb"),
        ["C2 90 string"] = (1, 6, "a$qmb"),
        // One U+FFFD per maximal subpart of invalid UTF-8.
        ["invalid C0 80"] = (1, 4, "\uFFFD\uFFFDA"),
        ["surrogate"] = (1, 5, "\uFFFD\uFFFD\uFFFDA"),
        ["bad utf8 F5"] = (1, 6, "\uFFFD\uFFFD\uFFFD\uFFFDA"),
        ["lone cont A0"] = (1, 4, "a\uFFFDb"),
        // A character that cancels a sequence is shown.
        ["e-acute in CSI"] = (1, 4, "éAx"),
        ["e-acute in CSI, C"] = (1, 4, "éCx"),
        ["han in CSI"] = (1, 5, "漢_Cx"),
        ["raw FF in CSI"] = (1, 4, "\uFFFDCx"),
        ["raw C3 A9 split"] = (1, 5, "é5Cx"),
        ["e-acute in ESC"] = (1, 4, "éEx"),
        ["raw FF in ESC"] = (1, 6, "ab\uFFFDEx"),
        ["e-acute after ESC #"] = (1, 4, "é8x"),
        // Line separators and noncharacters are not stored.
        ["u2028"] = (1, 4, "a\uFFFDb"),
        ["noncharacter"] = (1, 5, "\uFFFDx\uFFFDy"),
        // Nothing is protected from erasing.
        ["DECSCA DECSEL"] = (1, 5, ""),
        ["DECSED J"] = (1, 5, ""),
        // Rectangles are not changed.
        ["bce col1 DECERA"] = (1, 1, "abc"),
        ["bce col1 DECFRA"] = (1, 1, "abc"),
        // REP repeats within one row, and DEL does not count as something between.
        ["REP huge"] = (2, 2, new string('x', 80) + "|x"),
        ["REP after DEL"] = (1, 4, "aaa"),
        // A tab never moves left, and a tab backwards ends a pending wrap.
        ["LR HT outside"] = (1, 9, ""),
        ["LRMM HT past margin"] = (1, 17, ""),
        ["LR CHT 9 right of"] = (1, 73, ""),
        ["pending+CBT"] = (1, 74, new string('x', 72) + "zxxxxxxy"),
        // DECST8C sets the default tab stops; xterm 398 ignores it.
        ["DECST8C"] = (1, 9, ""),
        // xterm keeps half of a wide character.
        ["IRM pushes wide"] = (1, 2, "A" + new string('x', 78)),
        ["LR DCH split wide"] = (1, 3, "漢_    漢_"),
        // xterm puts the cursor above the region, where origin mode allows no position.
        ["DECRC in moved region"] = (1, 5, ""),
        // A single shift before a character outside ASCII breaks UTF-8 in xterm.
        ["SS2 UTF-8"] = (1, 4, "éqq"),
        ["SS2 mark"] = (1, 4, "a─q"),
        // A count of 0 is 1, as in every other sequence.
        ["T 0"] = (6, 1, "|aaaaaa|bbbbbb|cccccc|dddddd|eeeeee"),
    };

    /// <summary>The colors of the recorded xterm.</summary>
    private static readonly TerminalColors _colors = new(
        new Rgb(0),
        new Rgb(0xFFFFFF),
        new Rgb(0),
        [
            .. new[]
            {
                0x000000,
                0xCD0000,
                0x00CD00,
                0xCDCD00,
                0x0000EE,
                0xCD00CD,
                0x00CDCD,
                0xE5E5E5,
                0x7F7F7F,
                0xFF0000,
                0x00FF00,
                0xFFFF00,
                0x5C5CFF,
                0xFF00FF,
                0x00FFFF,
                0xFFFFFF,
            }.Select(value => new Rgb(value)),
        ]
    );

    public static TheoryData<string> Names => [.. Read().Select(fields => fields[0])];

    [Theory]
    [MemberData(nameof(Names))]
    public void The_screen_is_as_recorded(string name)
    {
        var fields = Read().Single(fields => fields[0] == name);
        var output = Bytes(fields[1]);
        // xterm reported its title here.
        var asked = output.AsSpan().LastIndexOf("\e[21t"u8);
        var screen = new TestScreen(80, 24, colors: _colors, answersColors: true).Write(
            output.AsSpan(0, Math.Max(asked, 0))
        );
        var title = screen.Title;
        screen.Write(output.AsSpan(Math.Max(asked, 0)));
        var problems = Compare(screen, title, fields);
        screen.Check();

        if (_deviations.TryGetValue(name, out var expected))
        {
            Assert.NotEmpty(problems);
            var (line, column, text) = expected;
            Assert.Equal((line, column), screen.Cursor);
            Assert.Equal(text, screen.Text.TrimEnd('|'));
            return;
        }
        if (RecordedDeviations.Answers.TryGetValue(name, out var answer))
        {
            Assert.StartsWith(
                $"{answer}, recorded ",
                Assert.Single(problems),
                StringComparison.Ordinal
            );
            return;
        }
        Assert.Empty(problems);
    }

    [Fact]
    public void Every_deviation_names_a_case() =>
        Assert.Subset(
            Names.Select(row => row.Data).ToHashSet(),
            _deviations.Keys.Concat(RecordedDeviations.Answers.Keys).ToHashSet()
        );

    private static List<string> Compare(TestScreen screen, string shownTitle, string[] fields)
    {
        var problems = new List<string>();
        var cursor = $"{screen.Cursor.Line};{screen.Cursor.Column}";
        if (cursor != fields[2])
        {
            problems.Add($"cursor {cursor}, recorded {fields[2]}");
        }
        foreach (var row in fields[3].Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var match = RowForm().Match(row);
            var (line, columns) = (Number(match.Groups[1]), Number(match.Groups[2]));
            var text = Encoding.UTF8.GetString(Bytes(match.Groups[3].Value)).PadRight(columns);
            for (var column = 0; column < columns; column++)
            {
                Compare(line, column + 1, text[column]);
            }
        }
        foreach (Match cell in CellForm().Matches(fields[4]))
        {
            var recorded = int.Parse(cell.Groups[3].Value, NumberStyles.HexNumber, null);
            Compare(
                Number(cell.Groups[1]),
                Number(cell.Groups[2]),
                recorded == 0 ? '_' : (char)recorded
            );
        }
        if (StyleForm().Match(fields[6]) is { Success: true } style)
        {
            var row = screen.Screen.Rows[Number(style.Groups[1]) - 1];
            var shown = "[" + SettingReport.Style(row.StyleAt(Number(style.Groups[2]) - 1));
            if (shown != style.Groups[3].Value)
            {
                problems.Add($"style {shown}, recorded {style.Groups[3]}");
            }
        }
        // This terminal does not report the title, so the recorded report is compared with its state.
        var recordedReplies = Encoding.UTF8.GetString(Bytes(fields[5]));
        if (
            TitleForm().Matches(recordedReplies) is [.., var title]
            && title.Groups[1].Value != shownTitle
        )
        {
            problems.Add($"title {shownTitle}, recorded {title.Groups[1]}");
        }
        var replies = screen.TakeReplies();
        if (replies != TitleForm().Replace(recordedReplies, ""))
        {
            problems.Add($"replies {Shown(replies)}, recorded {Shown(recordedReplies)}");
        }
        return problems;

        void Compare(int line, int column, char recorded)
        {
            var shown = screen.Show(screen.Screen.Rows[line - 1].TextAt(column - 1));
            if (!IsSame(shown, recorded))
            {
                problems.Add($"{line};{column} '{shown}', recorded '{recorded}'");
            }
        }
    }

    /// <summary>
    /// The recording has 16 bits per character, a precomposed one for a Latin letter with its first
    /// mark, and <c>_</c> for the second half of a wide character, a blank and U+FFFD alike.
    /// </summary>
    private static bool IsSame(string shown, char recorded)
    {
        if (recorded == '_')
        {
            return shown is "_" or " " or "\uFFFD";
        }
        var first = string.Concat(shown.EnumerateRunes().Take(2))
            .Normalize(NormalizationForm.FormC);
        return (char)first.EnumerateRunes().First().Value == recorded && first.Length == 1
            || (char)shown.EnumerateRunes().First().Value == recorded
                && (shown.Length == 1 || recorded > '\u0300');
    }

    private static string Shown(string text) => text.Replace("\e", "ESC").Replace("\a", "BEL");

    private static int Number(Group group) => int.Parse(group.Value, CultureInfo.InvariantCulture);

    /// <summary>Decodes <c>\u{...}</c>, a code point, and <c>\x..</c>, a byte.</summary>
    private static byte[] Bytes(string text)
    {
        var bytes = new List<byte>();
        foreach (Match part in Escape().Matches(text))
        {
            bytes.AddRange(
                part.Groups[1].Success
                    ? Encoding.UTF8.GetBytes(new Rune(Hex(part.Groups[1])).ToString())
                : part.Groups[2].Success ? [(byte)Hex(part.Groups[2])]
                : Encoding.ASCII.GetBytes(part.Value)
            );
        }
        return [.. bytes];

        static int Hex(Group group) => int.Parse(group.Value, NumberStyles.HexNumber, null);
    }

    private static IEnumerable<string[]> Read()
    {
        using var stream = typeof(RecordedCasesTests).Assembly.GetManifestResourceStream(
            "screen-cases.txt"
        );
        using var reader = new StreamReader(stream!);
        while (reader.ReadLine() is { } line)
        {
            if (!line.StartsWith('#'))
            {
                yield return line.Split('\t');
            }
        }
    }

    [GeneratedRegex(@"\\u\{([0-9a-f]+)\}|\\x([0-9a-f]{2})|.")]
    private static partial Regex Escape();

    [GeneratedRegex(@"\A(\d+):(\d+)=(.*)\z")]
    private static partial Regex RowForm();

    [GeneratedRegex("\e\\]l([^\e]*)\e\\\\")]
    private static partial Regex TitleForm();

    [GeneratedRegex(@"\A(\d+);(\d+)=(.*)\z")]
    private static partial Regex StyleForm();

    [GeneratedRegex(@"(\d+);(\d+)=([0-9a-f]+)")]
    private static partial Regex CellForm();
}
