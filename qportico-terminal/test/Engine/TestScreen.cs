using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The own engine as far as it goes without frames, with what it reports.</summary>
internal sealed class TestScreen : ITerminalEmulatorEvents
{
    private readonly StringBuilder _replies = new();

    internal TestScreen(
        int columns = 20,
        int lines = 5,
        int scrollback = 1000,
        int work = WorkBudget.Limit,
        PagePool? pool = null,
        TerminalColors? colors = null,
        bool answersColors = false,
        IPictureReceiver? receiver = null,
        Func<WorkBudget, PictureStore>? store = null
    )
    {
        var budget = new WorkBudget(work);
        Interpreter = new OutputInterpreter(
            new TerminalSize(columns, lines),
            new Scrollback(scrollback, pool ?? new PagePool()),
            colors ?? TestTerminal.Colors,
            this,
            budget,
            answersColors,
            store?.Invoke(budget),
            receiver
        );
        Rows = new RowSpace(Screen);
        View = new Viewport(Screen);
    }

    internal OutputInterpreter Interpreter { get; }

    internal Screen Screen => Interpreter.Screen;

    internal ModeSet Modes => Interpreter.Modes;

    internal WorkBudget Budget => Interpreter.Budget;

    internal LinkTable Links => Interpreter.Links;

    /// <summary>What the terminal reported, other than replies.</summary>
    internal List<string> Events { get; } = [];

    /// <summary>The title reported last.</summary>
    internal string Title { get; private set; } = "";

    /// <summary>The number of replies.</summary>
    internal int ReplyCount { get; private set; }

    /// <summary>Called for each reply.</summary>
    internal Action<string>? Replied { get; set; }

    /// <summary>Called for each reply and title.</summary>
    internal Action? Reported { get; set; }

    /// <summary>The pictures.</summary>
    internal PictureStore Pictures => Screen.Pictures!;

    /// <summary>The parts of pictures on the screen, see <see cref="PictureCheck.Places"/>.</summary>
    internal string Places =>
        string.Join(
            ' ',
            Enumerable
                .Range(0, Screen.Lines)
                .Select(line => (line, Places: PictureCheck.Places(Screen.Rows[line])))
                .Where(row => row.Places != "")
                .Select(row => $"{row.line}:{row.Places}")
        );

    internal RowSpace Rows { get; }

    internal Viewport View { get; }

    /// <summary>The scrollback, with <c>\</c> after a row that goes on in the next one.</summary>
    internal List<string> Kept
    {
        get
        {
            var (kept, view) = (new List<string>(), new RowView());
            var scrollback = Screen.Scrollback;
            for (var number = scrollback.First; number < scrollback.End; number++)
            {
                view.Show(scrollback.PageOf(number), number);
                kept.Add(
                    Show(view.Cells, view.Text)
                        + (view.Cells.Wrapped ? "\\" : "")
                        + PictureCheck.Places(view.Cells)
                );
            }
            return kept;
        }
    }

    /// <summary>The rows on the screen, joined by <c>|</c>.</summary>
    internal string Text => Visible(Rows.Live);

    /// <summary>The rows the view shows, joined by <c>|</c>.</summary>
    internal string ViewText => Visible(View.Top);

    /// <summary>The cursor as a program sees it, from 1.</summary>
    internal (int Line, int Column) Cursor =>
        Screen.Origin
            ? (Screen.Line - Screen.Margins.Top + 1, Screen.Column - Screen.Margins.Left + 1)
            : (Screen.Line + 1, Screen.Column + 1);

    /// <summary>The numbers of the rows that go on in the next one.</summary>
    internal string Wrapped =>
        string.Join(
            ',',
            Enumerable.Range(0, Screen.Lines).Where(line => Screen.Rows[line].Wrapped)
        );

    internal TestScreen Write(string output) => Write(Encoding.UTF8.GetBytes(output));

    /// <summary>Writes all, however often the parser returns early.</summary>
    internal TestScreen Write(ReadOnlySpan<byte> output)
    {
        while (output.Length > 0)
        {
            output = output[WriteOnce(output)..];
        }
        return this;
    }

    /// <summary>Writes once and gives the bytes read.</summary>
    internal int WriteOnce(ReadOnlySpan<byte> output) => Interpreter.Write(output);

    /// <summary>The replies since the last call.</summary>
    internal string TakeReplies()
    {
        var replies = _replies.ToString();
        _replies.Clear();
        return replies;
    }

    internal TestScreen Resize(int columns, int lines)
    {
        View.Resize(Interpreter, new TerminalSize(columns, lines));
        return this;
    }

    /// <summary>
    /// The text of a row without the blanks at its end; <c>_</c> is the second half of a wide
    /// character.
    /// </summary>
    internal string Show(Row row, IRowText? source = null) =>
        string.Concat(Enumerable.Range(0, row.Columns).Select(i => Show(row.TextAt(i), source)))
            .TrimEnd();

    /// <summary>The text of a cell: a space for a blank.</summary>
    internal string Show(uint text, IRowText? source = null)
    {
        if (text == CellText.Blank)
        {
            return " ";
        }
        if ((text & CellText.Second) != 0)
        {
            return "_";
        }
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        var count = (source ?? Screen.Text).Read(text, scalars);
        var shown = new StringBuilder();
        foreach (var scalar in scalars[..count])
        {
            shown.Append(new Rune(scalar));
        }
        return shown.ToString();
    }

    /// <summary>The background of each cell of a row, as a digit; other styles as <c>*</c>.</summary>
    internal string Colors(int line)
    {
        var row = Screen.Rows[line];
        return string.Concat(Enumerable.Range(0, row.Columns).Select(i => Color(row.StyleAt(i))));
    }

    /// <summary>The state outside the screen, for a comparison.</summary>
    internal string State
    {
        get
        {
            var modes = Enum.GetValues<Mode>().Where(mode => Modes[mode]);
            var palette = Interpreter.Palette;
            var colors = Enumerable.Range(0, Palette.Size).Select(index => palette[index]);
            Rgb[] others = [palette.Foreground, palette.Background, palette.Cursor];
            return $"{string.Join('+', modes)} {Modes.Mouse} {Modes.Shape} "
                + string.Join(' ', colors.Concat(others).Select(color => $"{color.Value:x}"));
        }
    }

    /// <summary>True when another screen shows the same and later output has the same effect.</summary>
    internal bool Shows(TestScreen other)
    {
        var (left, right) = (Screen, other.Screen);
        return (left.Line, left.Column, left.PendingWrap, left.Style, left.Charsets)
                == (right.Line, right.Column, right.PendingWrap, right.Style, right.Charsets)
            && (left.SingleShift, left.Margins, left.HasSideMargins, left.Origin)
                == (right.SingleShift, right.Margins, right.HasSideMargins, right.Origin)
            && (left.Insert, left.Wrap) == (right.Insert, right.Wrap)
            && State == other.State
            && Kept.SequenceEqual(other.Kept)
            && IsSame(left.MainRows, right.MainRows)
            && IsSame(left.AlternateRows, right.AlternateRows);
    }

    public void Input(ReadOnlyMemory<byte> input) => Assert.Fail("Output caused input");

    public void Reply(ReadOnlyMemory<byte> reply)
    {
        ReplyCount++;
        var text = Encoding.ASCII.GetString(reply.Span);
        _replies.Append(text);
        Replied?.Invoke(text);
        Reported?.Invoke();
    }

    void ITerminalEmulatorEvents.Title(string title)
    {
        Title = title;
        Events.Add($"title {title}");
        Reported?.Invoke();
    }

    public void Bell() => Events.Add("bell");

    public void CopyRequested(TerminalCopyRequest request) =>
        Events.Add($"copy {request.TextToCopy}");

    public void TransferOffered(TransferDirection direction) => Events.Add($"transfer {direction}");

    /// <summary>Fails when a row breaks what the classes promise about cells.</summary>
    internal void Check()
    {
        var margins = Screen.Margins;
        Assert.InRange(Screen.Line, 0, Screen.Lines - 1);
        Assert.InRange(Screen.Column, 0, Screen.Columns - 1);
        Assert.InRange(margins.Top, 0, margins.Bottom);
        Assert.InRange(margins.Bottom, 0, Screen.Lines - 1);
        Assert.InRange(margins.Left, 0, margins.Right);
        Assert.InRange(margins.Right, 0, Screen.Columns - 1);
        Assert.True(!Screen.Origin || Screen.IsInMargins);
        Assert.InRange(Screen.Clusters.Count, 0, Clusters.Capacity);
        Assert.InRange(Links.Count, 0, LinkTable.Capacity);
        Assert.InRange(Links.Bytes, 0, LinkTable.MostBytes);
        foreach (var rows in new[] { Screen.MainRows, Screen.AlternateRows })
        {
            for (var line = 0; line < rows?.Lines; line++)
            {
                Check(rows[line], Screen.Text);
            }
        }
        var view = new RowView();
        Assert.InRange(Rows.Live - Rows.First, 0, Screen.Scrollback.MostRows);
        Assert.InRange(View.Offset, 0, Rows.Live - Rows.First);
        for (var number = Rows.First; number < Rows.Live; number++)
        {
            Rows.Read(number, view);
            // Rows of an older width are above the others.
            Assert.True(
                number < Screen.Scrollback.FirstOf(Screen.Columns)
                    || Screen.Columns == view.Cells.Columns
            );
            Check(view.Cells, view.Text);
        }
        PictureCheck.Check(Screen);
    }

    private string Visible(long first)
    {
        var view = new RowView();
        return string.Join(
            '|',
            Enumerable
                .Range(0, Screen.Lines)
                .Select(line =>
                {
                    Rows.Read(first + line, view);
                    return Show(view.Cells, view.Text);
                })
        );
    }

    private void Check(Row row, IRowText source)
    {
        Assert.InRange(row.Used, 0, row.Columns);
        Assert.True(!row.Wrapped || !row.HasGap || row.TextAt(row.Columns - 1) == CellText.Blank);
        for (var column = 0; column < row.Columns; column++)
        {
            var text = row.TextAt(column);
            var next = column + 1 < row.Columns ? row.TextAt(column + 1) : CellText.Blank;
            var isWide = (text & CellText.Wide) != 0;
            var number = row.StyleAt(column).Link;
            Assert.True(
                row.PartAt(column).Picture == 0 || text == CellText.Blank && number == 0,
                "Text or a link under a picture"
            );
            Assert.True(number == 0 || !source.Link(number).IsEmpty, "A link that is gone");
            if (isWide != ((next & CellText.Second) != 0))
            {
                Assert.Fail($"Half a character at {column}: {Show(row, source)}");
            }
            if (text is CellText.Blank or CellText.SecondText)
            {
                continue;
            }
            Assert.Equal(isWide ? CellText.WideText : CellText.NarrowText, text & 0xFFC0_0000);
            foreach (var rune in Show(text, source).EnumerateRunes())
            {
                var category = Rune.GetUnicodeCategory(rune);
                Assert.True(
                    category
                        is not (
                            UnicodeCategory.Control
                            or UnicodeCategory.LineSeparator
                            or UnicodeCategory.ParagraphSeparator
                        )
                        && rune.Value is not (0x202E or 0x2066 or 0x200B or 0xFFFE)
                );
            }
        }
    }

    private static char Color(CellStyle style) =>
        style.IsDefault ? '.'
        : style == new CellStyle(0, style.Background, 0, 0) ? (char)('0' + (style.Background & 7))
        : '*';

    private static bool IsSame(Grid? left, Grid? right)
    {
        if (left == null || right == null || left.Saved != right.Saved)
        {
            return left == right;
        }
        for (var line = 0; line < left.Lines; line++)
        {
            var (one, two) = (left[line], right[line]);
            if (one.Wrapped != two.Wrapped)
            {
                return false;
            }
            for (var column = 0; column < one.Columns; column++)
            {
                if (
                    one.TextAt(column) != two.TextAt(column)
                    || one.StyleAt(column) != two.StyleAt(column)
                    || one.PartAt(column) != two.PartAt(column)
                )
                {
                    return false;
                }
            }
        }
        return true;
    }
}
