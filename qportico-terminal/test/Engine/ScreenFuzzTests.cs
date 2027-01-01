using System.Text;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Sends random output to two screens of a random size, one of them in pieces and with little work
/// per write, and changes their size. Nothing may throw, both must show the same, and
/// <see cref="TestScreen.Check()"/> must hold.
/// </summary>
public sealed class ScreenFuzzTests
{
    private const string Plain = "@ABCDEFGHIJKLMPSTXZ^`abdefgrsum";

    private static readonly string[] _texts =
    [
        "text",
        "a",
        " ",
        "漢字",
        "a漢",
        "漢a漢",
        "e\u0301",
        "漢\u0301\u0302",
        "\U0001F468\u200D\U0001F469",
        "\u202E\u2028\uFFFE\u00AD",
        "\u1112\u1161\u11AB",
        "\u00E9e\u0323\u0302\u1EC7",
        "\uAC01\u1100\u1161\u11A8\uAC00",
        "lqqk_~",
        "\u0301",
        "e\u034Fx\u0301",
        "\u001A",
        "0123456789012345678901234567890123456789",
    ];

    private static readonly string[] _sequences =
    [
        "\r\n",
        "\n",
        "\r",
        "\b",
        "\t",
        "\v",
        "\u000E",
        "\u000F",
        "\e6",
        "\e7",
        "\e8",
        "\e9",
        "\eD",
        "\eE",
        "\eH",
        "\eM",
        "\eN",
        "\eO",
        "\en",
        "\eo",
        "\e#8",
        "\e(0",
        "\e(B",
        "\e)0",
        "\e*0",
        "\e+0",
        "\e[!p",
        "\e[m",
        "\e[41m",
        "\e[1;4;32m",
        "\e[4h",
        "\e[4l",
        "\e[?5W",
        "\e[3J",
        "\ec",
        "\e[3g",
        "\e[?6h",
        "\e[?6l",
        "\e[?7h",
        "\e[?7l",
        "\e[?69h",
        "\e[?69l",
        "\e[?47h",
        "\e[?47l",
        "\e[?1047h",
        "\e[?1047l",
        "\e[?1049h",
        "\e[?1049l",
        "\e=",
        "\e>",
        "\eZ",
        "\a",
        "\e[20h",
        "\e[20l",
        "\e[?2026h",
        "\e[?2026l",
        "\e[?2031h",
        "\e[?2031l",
        "\e[?996n",
        "\e[>1u",
        "\e[<u",
        "\e[=1;2u",
        "\e[?u",
        "\e[>4;2m",
        "\e[>4n",
        "\e[?1;5;12;25;66;1000;1006;2004h",
        "\e[?1;5;12;25;66;1000;1006;2004l",
        "\e[?1;6;7;47;69;1002;1048;1049;2026s",
        "\e[?1;6;7;47;69;1002;1048;1049;2026r",
        "\e[5 q",
        "\e[c",
        "\e[>c",
        "\e[6n",
        "\e[?6n",
        "\e[18t",
        "\e[22t",
        "\e[23t",
        "\e[?7$p",
        "\e[4$p",
        "\eP$qm\e\\",
        "\eP$qr\e\\",
        "\eP$qs\e\\",
        "\eP$q q\e\\",
        "\e]2;one\a",
        "\e]0;two\u202E\e\\",
        "\e]4;1;?;2;#123;1;?\a",
        "\e]10;?;rgb:1/2/3;?\e\\",
        "\e]104;1\a",
        "\e]111\a",
        "\e]52;c;dGV4dA==\a",
        "\e]52;c;?\a",
        "\e]8;;http://a/\a",
        "\e]8;id=1;http://a/\e\\",
        "\e]8;id=2;http://b/\e\\",
        "\e]8;;http://b/ c\a",
        "\e]8;;\a",
        "\e]8;;",
        "\e\\",
        "\u0018",
        "**\u0018B00000000000000\r",
        "**\u0018B0100",
        "\eP0;1q\"1;1;9;9#1;2;9;9;9!30~-~\e\\",
        "\ePq#1~!3",
        "\eP;1q#2~!40?~\e\\",
        "\eP;1q@$!9?_--!30A\e\\\r",
        "\ePq\"1;1;500;50\e\\",
        "\e[?80h",
        "\e[?80l",
        "\e[?8452h",
        "\e[?8452l",
        "\e[14t\e[16t\e[?1;1S\e[?2;1S",
    ];

    /// <summary>Values of <c>CSI m</c> and what separates them.</summary>
    private static readonly string[] _styles =
    [
        .. ";;;;;;:::,0,1,2,3,4,5,7,21,24,31,38,38,38,48,48,53,58,58,59,97,104,255,256,65536".Split(
            ','
        ),
        "38;5;",
        "48;2;",
        "38:2::",
        "4:",
    ];

    [Fact]
    public void Random_output_never_breaks_the_screen()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        for (var sent = 0L; sent < TestSettings.FuzzBytes; )
        {
            var (columns, lines) = Size(random);
            var scrollback = random.Next(4) * random.Next(20);
            var whole = new TestScreen(columns, lines, scrollback, answersColors: true);
            var pieces = new TestScreen(
                columns,
                lines,
                scrollback,
                random.Next(1, 500),
                answersColors: true
            );
            var history = new List<byte>();
            try
            {
                for (var round = 0; round < 40; round++)
                {
                    if (random.Next(6) == 0)
                    {
                        (columns, lines) = Size(random);
                        history.AddRange(Encoding.ASCII.GetBytes($"<{columns} by {lines}>"));
                        whole.Resize(columns, lines);
                        pieces.Resize(columns, lines);
                    }
                    else if (random.Next(6) == 0)
                    {
                        whole.View.ScrollTo(random.Next(20));
                    }
                    var output = Generate(random);
                    history.AddRange(output);
                    whole.Write(output);
                    for (var at = 0; at < output.Length; )
                    {
                        var size = Math.Min(random.Next(1, 40), output.Length - at);
                        at += pieces.WriteOnce(output.AsSpan(at, size));
                    }
                    whole.Check();
                    Assert.True(whole.Shows(pieces), "The pieces give another screen");
                    Compare(whole, pieces);
                }
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"Seed {seed}, {columns} by {lines}, output {Convert.ToHexString([.. history])}",
                    exception
                );
            }
            sent += history.Count;
        }
    }

    /// <summary>
    /// A link changes no text. The strings here are complete, because the start of one takes in
    /// what follows.
    /// </summary>
    [Fact]
    public void Links_change_nothing_but_the_links()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        for (var round = 0; round < 300; round++)
        {
            var (columns, lines) = Size(random);
            var (plain, linked) = (new TestScreen(columns, lines), new TestScreen(columns, lines));
            for (var parts = 0; parts < 100; parts++)
            {
                var text = _texts[random.Next(_texts.Length)] + _sequences[random.Next(51)];
                var link = random.Next(3) == 0 ? "" : $"x:{random.Next(9)}";
                plain.Write(text);
                linked.Write($"\e]8;id={random.Next(3)};{link}\a{text}");
            }
            (columns, lines) = Size(random);
            plain.Resize(columns, lines);
            linked.Resize(columns, lines);

            Assert.True(plain.Text == linked.Text, $"Seed {seed}, round {round}");
            Assert.Equal(plain.Kept, linked.Kept);
            Assert.Equal((plain.Cursor, plain.State), (linked.Cursor, linked.State));
            linked.Check();
        }
    }

    /// <summary>The reports differ in number, because each write can give one, not in value.</summary>
    private static void Compare(TestScreen whole, TestScreen pieces)
    {
        Assert.Equal(whole.TakeReplies(), pieces.TakeReplies());
        Assert.Equal(whole.Title, pieces.Title);
        Assert.Equal(whole.Interpreter.HiddenBytes, pieces.Interpreter.HiddenBytes);
        Assert.Equal(whole.Links.Count, pieces.Links.Count);
        Assert.Equal(Transfers(whole), Transfers(pieces));

        static int Transfers(TestScreen screen) =>
            screen.Events.Count(report => report.StartsWith("transfer", StringComparison.Ordinal));
    }

    /// <summary>Gives the columns and rows of a screen, most often of a small one.</summary>
    internal static (int, int) Size(SeededRandom random) =>
        random.Next(8) switch
        {
            0 => (random.Next(1, 4), random.Next(1, 4)),
            1 => (random.Next(1, 200), random.Next(1, 60)),
            _ => (random.Next(1, 20), random.Next(1, 8)),
        };

    /// <summary>Gives output of up to 39 parts, some of them cut.</summary>
    internal static byte[] Generate(SeededRandom random)
    {
        var output = new List<byte>();
        for (var parts = random.Next(1, 40); parts > 0; parts--)
        {
            var part = Part(random);
            if (random.Next(20) == 0)
            {
                part = part[..random.Next(part.Length)];
            }
            output.AddRange(part);
        }
        return [.. output];
    }

    private static byte[] Part(SeededRandom random)
    {
        switch (random.Next(11))
        {
            case 10:
                return Encoding.UTF8.GetBytes(
                    $"\e[{string.Concat(random.GetItems(_styles, random.Next(1, 9)))}m"
                );
            case 0:
                var bytes = random.Bytes(random.Next(1, 20));
                return bytes;
            case 1:
            case 2:
            case 3:
                return Encoding.UTF8.GetBytes(_texts[random.Next(_texts.Length)]);
            case 4:
            case 5:
                return Encoding.UTF8.GetBytes(_sequences[random.Next(_sequences.Length)]);
            case 6:
                return Encoding.UTF8.GetBytes(
                    $"\e[{Number(random)}{(random.Next(2) == 0 ? " @" : " A")}"
                );
            case 7:
                return Encoding.UTF8.GetBytes(
                    $"\e[{Number(random)}{(random.Next(2) == 0 ? "'}" : "'~")}"
                );
            default:
                var parameters = string.Join(
                    ';',
                    Enumerable.Range(0, random.Next(4)).Select(_ => Number(random))
                );
                var final = Plain[random.Next(Plain.Length)];
                return Encoding.UTF8.GetBytes($"\e[{parameters}{final}");
        }
    }

    private static string Number(SeededRandom random) =>
        random.Next(12) switch
        {
            0 => "",
            1 => "0",
            2 => $"{random.Next(200)}",
            3 => "99999",
            _ => $"{random.Next(1, 9)}",
        };
}
