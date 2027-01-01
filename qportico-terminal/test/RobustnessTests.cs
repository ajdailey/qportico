using System.Diagnostics;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class RobustnessTests : ContractTests
{
    private static readonly string[] _samples =
    [
        "plain é漢\U0001F600e\u0301 text\r\n",
        "\e[1;31;48;5;20mcolored\e[38:2::1:2:3m\e[m",
        "\e[58;2;1;2;3;4munderlined\e[m\e[58:5:1m",
        "\e]0;tïtle\a\e]2;other\e\\",
        "\e]4;1;#123456;2;?\a\e]10;?\e\\\e]104\a",
        "\e]52;c;QUFB\a\e]8;;http://x\e\\link\e]8;;\e\\",
        "\ePq#0~~\e\\\eP$qm\e\\\eP+q544e\e\\\e_Gi=1;AAAA\e\\",
        "\e[?1049h\e[2J\e[3;4Hvim\e[?1049l",
        "\e[2;4r\e[5S\e[3T\e[2L\e[2M\e[r\eM\eD\eE",
        "\e[?1000;1002;1003;1006h\e[?2004;1004;7;45;6;69h\e[2;10s\e[?1000;69;6l",
        "\e(0lqqk\e(B\e)0\u000Ex\u000F\e*A\en\eN",
        "\e[c\e[>c\e[=c\e[5n\e[6n\e[?6n\e[18t\e[21t\e[?2026h\e[?2026$p\e[?2026l\e[?996n\e[?2031h\e[4$p\e[0x",
        "x\e[500b\e[99I\e[99Z\e[3g\eH\t",
        "\e[65;1;1;3;9$x\e[1;1;3;9$z\e[1;1;2;2;1;2;2;1$v\e[1;1;3;9;7$r\e[1;1;3;9${",
        "\e#8\e#3\e#6\e#5\e[4h\ea\e[4l\e[20h\n\e[20l",
        "\e[3J\e[2J\e[1J\e[K\e[?2J\e[?1K\e[1\"q\e[5 q",
        "\ec\e[!p\e7\e8\e[s\e[u\e[?5h\e[?5l\e[?25l\e[?25h",
        "\e[31\u0018x\e[3\e[4mx\e[3\r1mx\e]2;cut\u0018x",
        "\u009B31m\u009D0;c1\u009C\u0085\u0090x",
        "\r\n\r\n\b\b\v\f\a\u0005\0\u007F",
    ];

    /// <summary>Gives the state a renderer and a program can see.</summary>
    private static string Observe(TestTerminal terminal)
    {
        var frame = terminal.Frame;
        var cells = string.Join(' ', frame.Cells.ToArray().Select(cell => $"{cell}"));
        return $"{terminal.TakeReplies()}|{terminal.Titles.LastOrDefault()}|{frame.Cursor}|"
            + $"{frame.Foreground}|{frame.Background}|{frame.ScrollbackRows}|{frame.Modes}|{cells}";
    }

    [Fact]
    public void Output_cut_at_any_byte_gives_the_same_result()
    {
        foreach (var sample in _samples)
        {
            var output = Encoding.UTF8.GetBytes(sample);
            using var whole = Create(columns: 12, rows: 4);
            whole.Write(output);
            var expected = Observe(whole);

            for (var cut = 1; cut < output.Length; cut++)
            {
                using var terminal = Create(columns: 12, rows: 4);
                terminal.Write(output.AsSpan(0, cut));
                terminal.Write(output.AsSpan(cut));
                Assert.Equal(expected, Observe(terminal));
            }
        }
    }

    [Fact]
    public void Output_sent_byte_by_byte_gives_the_same_result()
    {
        var output = Encoding.UTF8.GetBytes(string.Concat(_samples));
        using var whole = Create();
        using var pieces = Create();

        whole.Write(output);
        foreach (var value in output)
        {
            pieces.Write([value]);
        }

        Assert.Equal(Observe(whole), Observe(pieces));
    }

    [Theory]
    [InlineData(new byte[] { 0xE6, 0xBC, 0x41 }, "\uFFFDA")]
    [InlineData(new byte[] { 0xFF, 0x41 }, "\uFFFDA")]
    [InlineData(new byte[] { 0xC0, 0x80, 0x41 }, "\uFFFD\uFFFDA")]
    [InlineData(new byte[] { 0xED, 0xA0, 0x80, 0x41 }, "\uFFFD\uFFFD\uFFFDA")]
    [InlineData(new byte[] { 0xE6, 0xBC, 0x1B, 0x5B, 0x6D, 0x41 }, "\uFFFDA")]
    public void Invalid_utf8_is_shown_as_replacement_characters(byte[] output, string text)
    {
        using var whole = Create(rows: 1);
        using var pieces = Create(rows: 1);

        whole.Write(output);
        foreach (var value in output)
        {
            pieces.Write([value]);
        }

        Assert.Equal(text, whole.Screen());
        Assert.Equal(text, pieces.Screen());
    }

    /// <summary>
    /// Sends mutated sequences between resizes, scrolling and selections. <c>QPORTICO_FUZZ_SEED</c>
    /// and <c>QPORTICO_FUZZ_BYTES</c> choose another run.
    /// </summary>
    [Fact]
    public void Random_output_never_throws_loops_or_leaves_an_invalid_frame()
    {
        var seed = TestSettings.FuzzSeed;
        var total = TestSettings.FuzzBytes;
        var random = new SeededRandom(seed);
        using var terminal = Create(columns: 80, rows: 24, scrollback: 200);
        byte[] output = [];
        try
        {
            for (var sent = 0; sent < total; sent += output.Length)
            {
                output = Mutate(random);
                // Each step has the whole bound, because the time of all of them depends on the host.
                var elapsed = Stopwatch.StartNew();
                terminal.Write(output);
                Act(terminal, random);
                Check(terminal);
                Assert.True(elapsed.Elapsed < TestSettings.Bound, $"Too slow after {sent} bytes");
            }
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException(
                $"Seed {seed}, output {Convert.ToHexString(output)}",
                exception
            );
        }
    }

    private static byte[] Mutate(SeededRandom random)
    {
        var output = new List<byte>();
        for (var i = random.Next(1, 20); i > 0; i--)
        {
            var sample = Encoding.UTF8.GetBytes(_samples[random.Next(_samples.Length)]).ToList();
            for (var changes = random.Next(4); changes > 0; changes--)
            {
                var at = random.Next(sample.Count);
                switch (random.Next(6))
                {
                    case 0:
                        sample[at] = (byte)random.Next(256);
                        break;
                    case 1:
                        sample.RemoveRange(at, random.Next(1, sample.Count - at + 1));
                        sample.Add((byte)random.Next(0x20, 0x7F));
                        break;
                    case 2:
                        sample.InsertRange(at, Encoding.ASCII.GetBytes($"{random.Next()}"));
                        break;
                    case 3:
                        sample.InsertRange(at, Encoding.ASCII.GetBytes($";{random.Next(300)};"));
                        break;
                    case 4:
                        sample.InsertRange(at, sample[..at]);
                        break;
                    default:
                        var intermediate = " !\"#$%&'*+?>="[random.Next(13)];
                        var final = (char)random.Next(0x40, 0x7F);
                        sample.InsertRange(
                            at,
                            Encoding.ASCII.GetBytes(
                                $"\e[{random.Next(70)};{random.Next(30)};{random.Next(9)}"
                                    + $"{intermediate}{final}"
                            )
                        );
                        break;
                }
            }
            output.AddRange(sample);
        }
        return [.. output];
    }

    private static void Act(TestTerminal terminal, SeededRandom random)
    {
        var emulator = terminal.Emulator;
        var unit = (SelectionUnit)random.Next(4);
        switch (random.Next(12))
        {
            case 0:
                emulator.Resize(new TerminalSize(random.Next(1, 120), random.Next(1, 50)));
                break;
            case 1:
                emulator.ScrollTo(random.Next(300));
                break;
            case 2:
                emulator.StartSelection(random.Next(120), random.Next(50), unit);
                break;
            case 3:
                emulator.ExtendSelection(random.Next(120), random.Next(50));
                break;
            case 4:
                emulator.SelectAll();
                break;
            case 5:
                emulator.SetColors(
                    TestTerminal.Colors with
                    {
                        Background = new Rgb(random.Next(2) * 0xFFFFFF),
                    }
                );
                break;
            case 6:
                emulator.Send(
                    new TerminalMouse(
                        (MouseAction)random.Next(5),
                        (MouseButton)random.Next(4),
                        random.Next(120),
                        random.Next(50)
                    )
                );
                break;
        }
    }

    private static void Check(TestTerminal terminal)
    {
        var frame = terminal.Frame;
        Assert.Equal(terminal.Emulator.Size, frame.Size);
        Assert.Equal(frame.Size.Columns * frame.Size.Rows, frame.Cells.Length);
        Assert.InRange(frame.Cursor.Column, 0, frame.Size.Columns - 1);
        Assert.InRange(frame.Cursor.Row, 0, frame.Size.Rows - 1);
        Assert.InRange(frame.ScrollOffset, 0, frame.ScrollbackRows);
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            var cells = frame.Row(row);
            for (var column = 0; column < cells.Length; column++)
            {
                var (text, width) = (cells[column].Text, cells[column].Width);
                var valid = width switch
                {
                    0 => text == null && column > 0 && cells[column - 1].Width == 2,
                    1 => true,
                    2 => column + 1 < cells.Length && cells[column + 1].Width == 0,
                    _ => false,
                };
                if (!valid || text is "" or " " || text?.Any(char.IsControl) == true)
                {
                    Assert.Fail($"Cell {column},{row}: '{text}' width {width}");
                }
            }
        }
        _ = terminal.SelectedText();
        var replies = terminal.TakeReplies();
        Assert.DoesNotContain(replies, c => char.IsControl(c) && c is not ('\e' or '\a'));
        terminal.TakeInput();
        Assert.All(terminal.Titles, title => Assert.DoesNotContain(title, char.IsControl));
        terminal.Titles.Clear();
    }
}
