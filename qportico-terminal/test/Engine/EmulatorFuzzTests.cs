using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Sends random output to two emulators, one of them in pieces and with little work per write, and
/// between writes changes the size, the view and the selection of both. Both must give the same
/// frames. The selected text must be what the frames showed as selected after the last action, but for
/// rows that left the scrollback.
/// </summary>
public sealed partial class EmulatorFuzzTests
{
    private static readonly string[] _texts =
    [
        "a",
        "\e",
        "\e[201~",
        "[201~",
        "\u009B",
        "\r\n",
        "\n",
        "\t",
        "\0",
        "漢",
        "\uD83D",
        "\uDE00",
    ];

    /// <summary>The actions that take the text anew.</summary>
    private static readonly string[] _selecting = ["start", "extend", "all"];

    [GeneratedRegex(@"^\e\[<\d+;(\d+);(\d+)[Mm]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SgrReport();

    [Fact]
    public void Frames_and_selections_agree_with_each_other()
    {
        var seed = TestSettings.FuzzSeed;
        var random = new SeededRandom(seed);
        for (var sent = 0L; sent < TestSettings.FuzzBytes / 4; )
        {
            var (columns, rows) = ScreenFuzzTests.Size(random);
            var scrollback = random.Next(3) * random.Next(20);
            using var whole = new TestTerminal(columns, rows, scrollback);
            using var pieces = new TestTerminal(columns, rows, scrollback, random.Next(1, 500));
            var history = new StringBuilder($"{columns} by {rows}, {scrollback}");
            var selected = "";
            try
            {
                for (var round = 0; round < 40; round++)
                {
                    var before = whole.Frame;
                    var cells = before.Cells.ToArray();
                    var pictures = Pictures(before);
                    var output = ScreenFuzzTests.Generate(random);
                    sent += output.Length;
                    history.Append(CultureInfo.InvariantCulture, $" {Convert.ToHexString(output)}");
                    whole.Write(output);
                    WritePieces(pieces, output, random);
                    Same(whole, pieces);
                    selected = CheckSelection(whole, selected);
                    for (var actions = random.Next(4); actions > 0; actions--)
                    {
                        var (name, act) = Action(random);
                        history.Append(CultureInfo.InvariantCulture, $" <{name}>");
                        act(whole.Emulator);
                        act(pieces.Emulator);
                        Same(whole, pieces);
                        var isSelecting = _selecting.Contains(name.Split(' ')[0]);
                        selected = CheckSelection(whole, isSelecting ? null : selected);
                    }
                    Assert.True(before.Cells.Span.SequenceEqual(cells), "An old frame changed");
                    Assert.Equal(pictures, Pictures(before));
                    CheckMouse(whole, random);
                    CheckPaste(whole, random);
                    pieces.Emulator.ScrollTo(whole.Frame.ScrollOffset);
                }
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"Seed {seed}: {history}", exception);
            }
        }
    }

    private static void WritePieces(TestTerminal terminal, byte[] output, SeededRandom random)
    {
        for (var at = 0; at < output.Length; )
        {
            var size = Math.Min(random.Next(1, 40), output.Length - at);
            at += terminal.Emulator.Write(output.AsSpan(at, size));
        }
    }

    private static (string, Action<ITerminalEmulator>) Action(SeededRandom random)
    {
        var (column, row) = (random.Next(-1, 25), random.Next(-1, 10));
        var unit = (SelectionUnit)random.Next(4);
        var offset = random.Next(30);
        var (columns, rows) = ScreenFuzzTests.Size(random);
        var cell = new CellPixels(random.Next(-3, 40), random.Next(300));
        var flags = random.Next(32);
        var key = new TerminalKeyPress(
            (TerminalKey)random.Next(Enum.GetValues<TerminalKey>().Length),
            (TerminalModifiers)random.Next(256),
            random.Next(2) == 0 ? "\u0416" : "7",
            random.Next(2) == 0 ? "\u0436" : null
        )
        {
            Action = (TerminalKeyAction)random.Next(3),
            Base = random.Next(2) == 0 ? ";" : null,
            Text = random.Next(2) == 0 ? "\u0416" : null,
            OnKeypad = random.Next(2) == 0,
        };
        return random.Next(15) switch
        {
            0 => ($"size {columns} by {rows}", e => e.Resize(new TerminalSize(columns, rows))),
            1 => ($"height {rows}", e => e.Resize(new TerminalSize(e.Size.Columns, rows))),
            2 or 3 => ($"scroll {offset}", e => e.ScrollTo(offset)),
            4 or 5 => ($"start {column},{row} {unit}", e => e.StartSelection(column, row, unit)),
            6 or 7 => ($"extend {column},{row}", e => e.ExtendSelection(column, row)),
            8 => ($"cell {cell}", e => e.SetCellPixels(cell)),
            9 => ("no pictures", e => e.SetPictures(false)),
            10 => ("pictures", e => e.SetPictures(true)),
            11 => ("reset", e => e.Reset(keepsText: true)),
            12 => ($"keys {flags}", e => e.Write(Encoding.ASCII.GetBytes($"\e[={flags}u"))),
            13 => ($"key {key}", e => e.Press(key)),
            _ => ("all", e => e.SelectAll()),
        };
    }

    private static void Same(TestTerminal whole, TestTerminal pieces)
    {
        var (one, two) = (whole.Frame, pieces.Frame);
        Check(one);
        Assert.True(one.Cells.Span.SequenceEqual(two.Cells.Span), "The cells differ");
        Assert.Equal(one.Links, two.Links);
        Assert.Equal(one.Wrapped, two.Wrapped);
        Assert.Equal(Pictures(one), Pictures(two));
        Assert.Equal(
            (one.Size, one.Cursor, one.Foreground, one.Background, one.Modes),
            (two.Size, two.Cursor, two.Foreground, two.Background, two.Modes)
        );
        Assert.Equal(
            (one.ScrollbackRows, one.ScrollOffset, one.HasSelection),
            (two.ScrollbackRows, two.ScrollOffset, two.HasSelection)
        );
        Assert.Equal(whole.SelectedText(), pieces.SelectedText());
    }

    /// <summary>The places of a frame, each with a number for the pixels of its picture.</summary>
    private static List<(PicturePlace, int)> Pictures(TerminalFrame frame) =>
        [
            .. frame.Pictures.Select(place =>
            {
                var hash = new HashCode();
                foreach (var pixel in place.Picture is { } shown ? PictureCheck.Pixels(shown) : [])
                {
                    hash.Add(pixel);
                }
                return (place with { Picture = null }, hash.ToHashCode());
            }),
        ];

    private static void Check(TerminalFrame frame)
    {
        PictureCheck.Check(frame);
        var used = new bool[frame.Links.Length + 1];
        Assert.Equal(frame.Size.Rows, frame.Wrapped.Length);
        Assert.InRange(frame.Cursor.Column, 0, frame.Size.Columns - 1);
        Assert.InRange(frame.Cursor.Row, 0, frame.Size.Rows - 1);
        Assert.InRange(frame.ScrollOffset, 0, frame.ScrollbackRows);
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            var cells = frame.Row(row);
            for (var column = 0; column < cells.Length; column++)
            {
                var cell = cells[column];
                var isSecond = column > 0 && cells[column - 1].Width == 2;
                Assert.True(cell.Width == 0 == isSecond, $"Half a character at {column},{row}");
                Assert.True(cell.Width < 2 || column + 1 < cells.Length);
                Assert.True(!isSecond || cell.Text == null);
                Assert.True(!isSecond || cell.Selected == cells[column - 1].Selected);
                Assert.False(cell.Text is "" or " " || cell.Text?.Any(char.IsControl) == true);
                Assert.True(cell.Link < used.Length, "A link the frame does not have");
                used[cell.Link] = true;
            }
        }
        Assert.DoesNotContain(false, used[1..]);
        Assert.All(frame.Links, link =>
        {
            Assert.NotEmpty(link.Address);
            Assert.DoesNotContain(link.Address, c => c is < '!' or > '~');
        });
    }

    /// <summary>Reads all rows through the view and puts the selected cells together.</summary>
    /// <param name="terminal">The terminal.</param>
    /// <param name="before">The copy before, or null when the user selected something since.</param>
    /// <returns>The copy.</returns>
    private static string CheckSelection(TestTerminal terminal, string? before)
    {
        var emulator = terminal.Emulator;
        var offset = terminal.Frame.ScrollOffset;
        var actual = emulator.SelectedText();
        var rows = new List<(TerminalCell[] Cells, bool Wrapped)>();
        for (var above = terminal.Frame.ScrollbackRows; above > 0; above--)
        {
            emulator.ScrollTo(above);
            rows.Add((terminal.Frame.Row(0).ToArray(), terminal.Frame.Wrapped[0]));
        }
        emulator.ScrollTo(0);
        var live = terminal.Frame;
        for (var row = 0; row < live.Size.Rows; row++)
        {
            rows.Add((live.Row(row).ToArray(), live.Wrapped[row]));
        }
        emulator.ScrollTo(offset);

        var selected = rows.Where(row => row.Cells.Any(cell => cell.Selected)).ToList();
        Assert.Equal(terminal.Frame.HasSelection, selected.Count > 0);
        Assert.True(
            terminal.Frame.SelectionChanged
                || CanBe(selected, actual, joined: true)
                || CanBe(selected, actual, joined: false),
            $"Copied '{actual}'"
        );
        Assert.True(
            before == null || actual == "" || before.EndsWith(actual, StringComparison.Ordinal),
            $"Copied '{actual}' after '{before}'"
        );
        return actual;
    }

    /// <summary>
    /// Tells whether a text is that of the selected cells, with wrapped rows joined or, for a
    /// rectangle, row by row. A frame does not tell whether a blank last cell before a wrap is a gap,
    /// so both readings are followed.
    /// </summary>
    private static bool CanBe(
        List<(TerminalCell[] Cells, bool Wrapped)> rows,
        string actual,
        bool joined
    )
    {
        HashSet<(string Text, int LineStart)> readings = [("", 0)];
        for (var row = 0; row < rows.Count; row++)
        {
            var (cells, wrapped) = rows[row];
            var shown = string.Concat(cells.Select(Shown));
            var (isLast, last) = (row == rows.Count - 1, Shown(cells[^1]));
            string[] texts =
                wrapped && cells[^1] is { Width: 1, Text: null }
                    ? [shown, shown[..^last.Length]]
                    : [shown];
            readings =
            [
                .. from reading in readings
                from text in texts
                select wrapped && joined && !isLast
                    ? (reading.Text + text, reading.LineStart)
                    : EndLine(reading.Text + text, reading.LineStart, isLast) into next
                // The blanks at the end can still go.
                where actual.StartsWith(next.Item1.TrimEnd(' '), StringComparison.Ordinal)
                select next,
            ];
        }
        return readings.Any(reading => reading.Text == actual);

        static string Shown(TerminalCell cell) =>
            !cell.Selected || cell.Width == 0 ? "" : cell.Text ?? new string(' ', cell.Width);

        static (string, int) EndLine(string text, int lineStart, bool isLast)
        {
            var end = text.Length;
            while (end > lineStart && text[end - 1] == ' ')
            {
                end--;
            }
            text = text[..end] + (isLast ? "" : "\n");
            return (text, text.Length);
        }
    }

    private static void CheckMouse(TestTerminal terminal, SeededRandom random)
    {
        var mouse = new TerminalMouse(
            (MouseAction)random.Next(5),
            (MouseButton)random.Next(4),
            random.Next(-5, 300),
            random.Next(-5, 300)
        );
        var frame = terminal.Frame;
        terminal.TakeInput();

        var sent = terminal.Emulator.Send(mouse);

        var input = terminal.TakeInput();
        Assert.Equal(sent, input.Length > 0);
        if (!frame.Modes.HasFlag(TerminalModes.Mouse))
        {
            var isWheel = mouse.Action is MouseAction.WheelUp or MouseAction.WheelDown;
            Assert.True(!sent || isWheel && frame.Modes.HasFlag(TerminalModes.AlternateScreen));
        }
        if (SgrReport().Match(input) is { Success: true } report)
        {
            var row = Math.Clamp(mouse.Row, 0, frame.Size.Rows - 1) - frame.ScrollOffset;
            Assert.InRange(row, 0, frame.Size.Rows - 1);
            Assert.Equal($"{row + 1}", report.Groups[2].Value);
            Assert.InRange(
                int.Parse(report.Groups[1].Value, CultureInfo.InvariantCulture),
                1,
                frame.Size.Columns
            );
        }
    }

    private static void CheckPaste(TestTerminal terminal, SeededRandom random)
    {
        var offset = terminal.Frame.ScrollOffset;
        terminal.Emulator.Paste(string.Concat(random.GetItems(_texts, random.Next(8))));
        var input = terminal.TakeInput();
        if (terminal.Frame.Modes.HasFlag(TerminalModes.BracketedPaste) && input.Length > 0)
        {
            Assert.StartsWith("\e[200~", input, StringComparison.Ordinal);
            Assert.EndsWith("\e[201~", input, StringComparison.Ordinal);
            input = input[6..^6];
        }
        Assert.DoesNotContain(input, c => char.IsControl(c) && c is not ('\r' or '\t'));
        terminal.Emulator.ScrollTo(offset);
    }
}
