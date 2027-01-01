using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>
/// Draws a <see cref="TerminalFrame"/>: the backgrounds, the pictures, for each row the text in runs of one
/// font and color with every glyph placed on its column and the lines, then the cursor. For the UI
/// thread.
/// </summary>
internal sealed class FramePainter : IDisposable
{
    private const int _largestShaped = 512;

    /// <summary>The lines over the text; <see cref="UnderlinePainter"/> has the others.</summary>
    private const TerminalStyle _lines = TerminalStyle.Strikethrough | TerminalStyle.Overline;

    private const TerminalStyle _faces = TerminalStyle.Bold | TerminalStyle.Italic;

    /// <summary>The characters of a glyph run, which only its hit test reads.</summary>
    private static readonly ReadOnlyMemory<char> _characters = new([
        .. Enumerable.Repeat(' ', TerminalSize.Largest),
    ]);

    private readonly BrushCache _brushes = new();
    private readonly UnderlinePainter _underlines;
    private readonly Dictionary<CellColors, Rgb> _readable = [];
    private readonly Dictionary<
        (string Text, TerminalStyle Style, Rgb Color),
        TextLayout
    > _shaped = [];
    private readonly List<GlyphInfo> _glyphs = new(TerminalSize.Largest);
    private readonly BoxDrawing _boxes;
    private readonly PicturePainter _pictures;

    /// <summary>Creates a painter.</summary>
    /// <param name="font">The font.</param>
    /// <param name="pictures">The bitmaps of the pictures.</param>
    internal FramePainter(CellFont font, PictureCache pictures)
    {
        Font = font;
        _boxes = new BoxDrawing(font, new BrushCache());
        _pictures = new PicturePainter(font, pictures);
        _underlines = new UnderlinePainter(font, _brushes);
    }

    /// <summary>The font.</summary>
    internal CellFont Font { get; }

    /// <summary>Draws a frame.</summary>
    /// <param name="context">Where to draw.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="look">The colors of selected text.</param>
    /// <param name="origin">The place of the first cell, on a pixel.</param>
    /// <param name="focused">False to draw a block cursor as an outline.</param>
    internal void Draw(
        DrawingContext context,
        TerminalFrame frame,
        TerminalLook look,
        Point origin,
        bool focused
    )
    {
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            DrawBackgrounds(context, frame.Row(row), frame, look, RowAt(origin, row));
        }
        _pictures.Draw(context, frame, look, origin);
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            var cells = frame.Row(row);
            var at = RowAt(origin, row);
            _underlines.Draw(context, cells, frame, look, _readable, at);
            DrawText(context, cells, frame, look, at);
        }
        if (frame.Cursor is { Visible: true } cursor)
        {
            DrawCursor(context, frame, cursor, origin, focused);
        }
    }

    /// <summary>The number of shaped texts kept.</summary>
    internal int Shaped => _shaped.Count;

    /// <summary>Frees the shaped texts.</summary>
    public void Dispose()
    {
        foreach (var layout in _shaped.Values)
        {
            layout.Dispose();
        }
        _shaped.Clear();
    }

    /// <summary>Draws the text an input method composes, over the cells from the cursor on.</summary>
    /// <param name="context">Where to draw.</param>
    /// <param name="text">The text.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="at">The place of the cursor.</param>
    internal void DrawPreedit(DrawingContext context, string text, TerminalFrame frame, Point at)
    {
        using var layout = Shape(text, TerminalStyle.None, frame.Foreground);
        var width = Math.Ceiling(layout.Width / Font.Width) * Font.Width;
        context.FillRectangle(
            _brushes.Get(frame.Background),
            new Rect(at.X, at.Y, width, Font.Height)
        );
        layout.Draw(context, at.WithY(at.Y + Font.Baseline - layout.Baseline));
        DrawLine(context, frame.Foreground, at, Font.UnderlineTop, width);
    }

    private void DrawBackgrounds(
        DrawingContext context,
        ReadOnlySpan<TerminalCell> cells,
        TerminalFrame frame,
        TerminalLook look,
        Point at
    )
    {
        var start = 0;
        while (start < cells.Length)
        {
            var color = Behind(cells[start], look);
            var end = start + 1;
            while (end < cells.Length && Behind(cells[end], look) == color)
            {
                end++;
            }
            if (color != frame.Background)
            {
                context.FillRectangle(
                    _brushes.Get(color),
                    new Rect(X(at, start), at.Y, (end - start) * Font.Width, Font.Height)
                );
            }
            start = end;
        }
    }

    private static Rgb Behind(in TerminalCell cell, TerminalLook look) =>
        cell.Selected ? look.Selection : cell.Background;

    private void DrawText(
        DrawingContext context,
        ReadOnlySpan<TerminalCell> cells,
        TerminalFrame frame,
        TerminalLook look,
        Point at
    )
    {
        var run = default(TextRun);
        for (var column = 0; column < cells.Length; column++)
        {
            ref readonly var cell = ref cells[column];
            if (cell.Text is not { } text)
            {
                if ((cell.Style & _lines) != 0 && cell.Width == 1)
                {
                    var blank = CellColors.Of(cell, frame, look, _readable);
                    DrawLines(context, cell, blank.Text, at.WithX(X(at, column)), 1);
                }
                continue;
            }
            var colors = CellColors.Of(cell, frame, look, _readable);
            var place = at.WithX(X(at, column));
            if ((cell.Style & _lines) != 0)
            {
                DrawLines(context, cell, colors.Text, place, cell.Width);
            }
            if (text == " ")
            {
                continue;
            }
            if (BoxDrawing.Covers(text))
            {
                _boxes.Draw(context, text[0], colors.Text, colors.Behind, place);
            }
            else if (Font.Glyph(text, cell.Style, cell.Width) is { } glyph)
            {
                if (!run.Takes(glyph, colors.Text))
                {
                    DrawRun(context, run, at);
                    run = new TextRun(glyph, colors.Text, column);
                }
                Add(run, glyph, column);
            }
            else
            {
                DrawShaped(context, text, cell, colors.Text, place);
            }
        }
        DrawRun(context, run, at);
    }

    /// <summary>
    /// Adds a glyph. The advance of the one before it reaches to this column, whatever its own width.
    /// </summary>
    private void Add(TextRun run, CellGlyph glyph, int column)
    {
        if (_glyphs.Count > 0)
        {
            var last = _glyphs[^1];
            _glyphs[^1] = new GlyphInfo(
                last.GlyphIndex,
                last.GlyphCluster,
                (column - run.Start - last.GlyphCluster) * Font.Width,
                last.GlyphOffset
            );
        }
        _glyphs.Add(
            new GlyphInfo(glyph.Index, column - run.Start, Font.Width, new Vector(glyph.Left, 0))
        );
    }

    private void DrawRun(DrawingContext context, TextRun run, Point at)
    {
        if (_glyphs.Count == 0)
        {
            return;
        }
        using var glyphs = new GlyphRun(
            run.Face!,
            run.Size,
            _characters[..(_glyphs[^1].GlyphCluster + 1)],
            _glyphs.ToArray(),
            new Point(X(at, run.Start), at.Y + Font.Baseline)
        );
        context.DrawGlyphRun(_brushes.Get(run.Color), glyphs);
        _glyphs.Clear();
    }

    /// <summary>Draws a character with marks, or one of several joined code points.</summary>
    private void DrawShaped(
        DrawingContext context,
        string text,
        in TerminalCell cell,
        Rgb color,
        Point at
    )
    {
        var key = (text, cell.Style & _faces, color);
        if (!_shaped.TryGetValue(key, out var layout))
        {
            if (_shaped.Count >= _largestShaped)
            {
                Dispose();
            }
            layout = Shape(text, key.Item2, color);
            _shaped.Add(key, layout);
        }
        var cells = new Rect(at.X, at.Y, cell.Width * Font.Width, Font.Height);
        using var clip = context.PushClip(
            cells.Inflate(new Thickness(0, Font.Height, 0, Font.Height))
        );
        layout.Draw(context, at.WithY(at.Y + Font.Baseline - layout.Baseline));
    }

    private TextLayout Shape(string text, TerminalStyle style, Rgb color) =>
        new(text, Font.Typeface(style), Font.Size, _brushes.Get(color));

    private void DrawLines(
        DrawingContext context,
        in TerminalCell cell,
        Rgb color,
        Point at,
        int columns
    )
    {
        var width = columns * Font.Width;
        if (cell.Style.HasFlag(TerminalStyle.Strikethrough))
        {
            DrawLine(context, color, at, Font.StrikethroughTop, width);
        }
        if (cell.Style.HasFlag(TerminalStyle.Overline))
        {
            DrawLine(context, color, at, 0, width);
        }
    }

    private void DrawLine(DrawingContext context, Rgb color, Point at, double top, double width) =>
        context.FillRectangle(_brushes.Get(color), new Rect(at.X, at.Y + top, width, Font.Line));

    private void DrawCursor(
        DrawingContext context,
        TerminalFrame frame,
        TerminalCursor cursor,
        Point origin,
        bool focused
    )
    {
        if (cursor.Column >= frame.Size.Columns || cursor.Row >= frame.Size.Rows)
        {
            return;
        }
        var cell = frame.Row(cursor.Row)[cursor.Column];
        var at = new Point(X(origin, cursor.Column), origin.Y + (cursor.Row * Font.Height));
        var whole = new Rect(at.X, at.Y, Math.Max((byte)1, cell.Width) * Font.Width, Font.Height);
        var brush = _brushes.Get(cursor.Color);
        var thick = 2 * Font.Line;
        switch (cursor.Shape)
        {
            case CursorShape.Bar:
                context.FillRectangle(brush, whole.WithWidth(thick));
                break;
            case CursorShape.Underline:
                context.FillRectangle(
                    brush,
                    new Rect(at.X, whole.Bottom - thick, whole.Width, thick)
                );
                break;
            case CursorShape.Block when !focused:
                context.DrawRectangle(new Pen(brush, Font.Line), whole.Deflate(Font.Line / 2));
                break;
            default:
                context.FillRectangle(brush, whole);
                DrawUnderCursor(context, frame, cell, cursor.Color, at);
                break;
        }
    }

    /// <summary>Draws the text of the cell under a block cursor in the color of the background.</summary>
    private void DrawUnderCursor(
        DrawingContext context,
        TerminalFrame frame,
        in TerminalCell cell,
        Rgb cursor,
        Point at
    )
    {
        if (cell.Text is not { } text || cell.Width == 0)
        {
            return;
        }
        if (BoxDrawing.Covers(text))
        {
            _boxes.Draw(context, text[0], frame.Background, cursor, at);
        }
        else if (Font.Glyph(text, cell.Style, cell.Width) is { } glyph)
        {
            Add(new TextRun(glyph, frame.Background, 0), glyph, 0);
            DrawRun(context, new TextRun(glyph, frame.Background, 0), at);
        }
        else
        {
            DrawShaped(context, text, cell, frame.Background, at);
        }
    }

    private Point RowAt(Point origin, int row) => origin.WithY(origin.Y + (row * Font.Height));

    private double X(Point origin, int column) => origin.X + (column * Font.Width);

    /// <summary>What the glyphs of a run share.</summary>
    private readonly record struct TextRun(GlyphTypeface? Face, double Size, Rgb Color, int Start)
    {
        internal TextRun(CellGlyph glyph, Rgb color, int start)
            : this(glyph.Face, glyph.Size, color, start) { }

        internal bool Takes(CellGlyph glyph, Rgb color) =>
            Face == glyph.Face && Size == glyph.Size && Color == color;
    }
}
