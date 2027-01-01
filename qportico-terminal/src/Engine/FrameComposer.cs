using System.Runtime.InteropServices;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Copies what shows into a frame that shares nothing with the terminal, so that it can go to
/// another thread.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="modes">The modes.</param>
/// <param name="palette">The colors.</param>
/// <param name="selection">The selection.</param>
/// <param name="marks">Marks the matches of the search.</param>
internal sealed class FrameComposer(
    Screen screen,
    ModeSet modes,
    Palette palette,
    SelectionRange selection,
    SearchMarks marks
)
{
    private readonly ShownRow _row = new(screen);
    private readonly TextCache _texts = new();
    private readonly FrameLinks _links = new();
    private readonly FrameColors _lines = new();
    private readonly FramePictures _pictures = new(screen.Pictures);
    private Rgb _foreground;
    private Rgb _background;

    /// <summary>Copies the rows.</summary>
    /// <param name="top">The number of the first visible row.</param>
    internal TerminalFrame Compose(long top)
    {
        (_foreground, _background) = modes[Mode.Reverse]
            ? (palette.Background, palette.Foreground)
            : (palette.Foreground, palette.Background);
        var cells = new TerminalCell[screen.Columns * screen.Lines];
        var wrapped = new bool[screen.Lines];
        for (var line = 0; line < screen.Lines; line++)
        {
            _row.Read(top + line);
            wrapped[line] = _row.Continues;
            var shown = cells.AsSpan(line * screen.Columns, screen.Columns);
            Copy(shown);
            _pictures.Add(line, _row.Cells.Pictures, shown);
        }
        marks.Mark(cells, top);
        return new TerminalFrame(
            new TerminalSize(screen.Columns, screen.Lines),
            cells,
            Cursor(top),
            _foreground,
            _background,
            (int)(_row.Rows.Live - _row.Rows.First),
            (int)(_row.Rows.Live - top),
            selection.Exists,
            Modes()
        )
        {
            Links = _links.Take(),
            LineColors = _lines.Take(),
            Pictures = _pictures.Take(),
            SelectionChanged = selection.IsChanged,
            Wrapped = ImmutableCollectionsMarshal.AsImmutableArray(wrapped),
        };
    }

    private TerminalModes Modes() =>
        (modes.Mouse == MouseTracking.None ? 0 : TerminalModes.Mouse)
        | (screen.IsAlternate ? TerminalModes.AlternateScreen : 0)
        | (modes[Mode.BracketedPaste] ? TerminalModes.BracketedPaste : 0);

    private TerminalCursor Cursor(long top)
    {
        var row = _row.Rows.Live + screen.Line - top;
        var visible = row < screen.Lines;
        return new TerminalCursor(
            screen.Column,
            visible ? (int)row : screen.Lines - 1,
            visible && modes[Mode.CursorVisible],
            modes.Shape,
            palette.Cursor,
            modes[Mode.CursorBlinks]
        );
    }

    private void Copy(Span<TerminalCell> cells)
    {
        _links.StartRow(_row.Text);
        var row = _row.Cells;
        var stored = Math.Min(row.Used, cells.Length);
        var styles = row.Style;
        var style = default(CellStyle);
        var look = Resolve(style);
        var texts = row.Text[..stored];
        for (var column = 0; column < texts.Length; column++)
        {
            if (!styles.IsEmpty && !styles[column].IsSame(in style))
            {
                style = styles[column];
                look = Resolve(style);
            }
            cells[column] = Cell(texts[column], look);
        }
        if (stored == cells.Length)
        {
            // The edge can cut a wide character here.
            cells[^1] = Cell(_row.TextAt(stored - 1), look);
        }
        // The cells that are not stored are equal, and a narrower row leaves blank ones after them.
        var columns = Math.Min(row.Columns, cells.Length);
        if (stored < columns)
        {
            cells[stored..columns].Fill(Cell(_row.TextAt(stored), Resolve(row.FillStyle)));
        }
        cells[columns..].Fill(Cell(CellText.Blank, Resolve(default)));

        var (from, to) = selection.Span(_row);
        for (var column = from; column <= to; column++)
        {
            cells[column] = cells[column] with { Selected = true };
        }
    }

    private TerminalCell Cell(uint text, in Look look) =>
        new(
            look.Hidden ? null : _texts.Get(text, _row.Text),
            (text & CellText.Second) != 0 ? (byte)0
                : (text & CellText.Wide) != 0 ? (byte)2
                : (byte)1,
            look.Foreground,
            look.Background,
            look.Style,
            false,
            look.Link,
            look.Line
        );

    private Look Resolve(CellStyle style)
    {
        var text = Color(style.Foreground, _foreground);
        var back = Color(style.Background, _background);
        var attributes = style.Attributes;
        if (attributes == 0)
        {
            // Most styles are only colors.
            return new Look(
                text,
                back,
                TerminalStyle.None,
                style.Link == 0 || text == back ? (ushort)0 : _links.Number(style.Link),
                false
            );
        }
        if ((attributes & CellAttributes.Inverse) != 0)
        {
            (text, back) = (back, text);
        }
        if ((attributes & CellAttributes.Dim) != 0)
        {
            text = Halfway(text, back);
        }
        if ((attributes & CellAttributes.Hidden) != 0)
        {
            return new Look(text, back, TerminalStyle.None, 0, true);
        }
        var line =
            style.Line != 0 && (attributes & CellAttributes.AnyUnderline) != 0
                ? _lines.Number(Color(style.Line, text))
                : (ushort)0;
        // Nothing that does not show has a link, or a click could open it.
        var link = text == back ? (ushort)0 : _links.Number(style.Link);
        return new Look(text, back, Style(attributes), link, false, line);
    }

    private Rgb Color(uint color, Rgb standard) =>
        color == 0 ? standard
        : CellColor.IndexOf(color) is { } index ? palette[index]
        : CellColor.ValueOf(color) is { } value ? new Rgb(value)
        : standard;

    private static Rgb Halfway(Rgb one, Rgb other) =>
        new(((one.R + other.R) / 2 << 16) | ((one.G + other.G) / 2 << 8) | ((one.B + other.B) / 2));

    private static TerminalStyle Style(uint attributes) =>
        ((attributes & CellAttributes.Bold) != 0 ? TerminalStyle.Bold : 0)
        | ((attributes & CellAttributes.Italic) != 0 ? TerminalStyle.Italic : 0)
        | Underline(attributes)
        | ((attributes & CellAttributes.Strikethrough) != 0 ? TerminalStyle.Strikethrough : 0)
        | ((attributes & CellAttributes.Overline) != 0 ? TerminalStyle.Overline : 0);

    /// <summary>A double line counts before a shape, which <c>21</c> does not end.</summary>
    private static TerminalStyle Underline(uint attributes) =>
        (attributes & CellAttributes.AnyUnderline) == 0 ? 0
        : (attributes & CellAttributes.DoubleUnderline) != 0
            ? TerminalStyle.Underline | TerminalStyle.DoubleUnderline
        : ((attributes & CellAttributes.Shape) >> CellAttributes.ShapeShift) switch
        {
            0 => TerminalStyle.Underline,
            1 => TerminalStyle.Underline | TerminalStyle.CurlyUnderline,
            2 => TerminalStyle.Underline | TerminalStyle.DottedUnderline,
            _ => TerminalStyle.Underline | TerminalStyle.DashedUnderline,
        };

    private readonly record struct Look(
        Rgb Foreground,
        Rgb Background,
        TerminalStyle Style,
        ushort Link,
        bool Hidden,
        ushort Line = 0
    );
}
