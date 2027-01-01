using System.Numerics;
using Avalonia;
using Avalonia.Media;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>
/// Draws the underlines of a row, which go below its text. Each shape consists of whole pixels, repeats in every
/// cell and stays in the row. For the UI thread.
/// </summary>
/// <param name="font">The font.</param>
/// <param name="brushes">The brushes.</param>
internal sealed class UnderlinePainter(CellFont font, BrushCache brushes)
{
    private const TerminalStyle _shapes =
        TerminalStyle.DoubleUnderline
        | TerminalStyle.CurlyUnderline
        | TerminalStyle.DottedUnderline
        | TerminalStyle.DashedUnderline;

    /// <summary>
    /// The shapes over 1, 2, 4 and so on up to 512 cells, so that a row needs few figures whatever its length.
    /// </summary>
    private readonly Dictionary<(TerminalStyle Shape, int Columns), Geometry> _figures = [];

    /// <summary>Draws the underlines of a row.</summary>
    /// <param name="context">Where to draw.</param>
    /// <param name="cells">The cells.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="look">The colors of selected text.</param>
    /// <param name="readable">Keeps the readable colors.</param>
    /// <param name="at">The place of the first cell.</param>
    internal void Draw(
        DrawingContext context,
        ReadOnlySpan<TerminalCell> cells,
        TerminalFrame frame,
        TerminalLook look,
        Dictionary<CellColors, Rgb> readable,
        Point at
    )
    {
        var run = default(Run);
        for (var column = 0; column < cells.Length; column++)
        {
            ref readonly var cell = ref cells[column];
            if ((cell.Style & TerminalStyle.Underline) == 0 || cell.Width == 0)
            {
                continue;
            }
            var shape = cell.Style & _shapes;
            var color = CellColors.OfLine(cell, frame, look, readable);
            if (run.Columns == 0 || run.End != column || (run.Shape, run.Color) != (shape, color))
            {
                Draw(context, run, at);
                run = new Run(column, 0, shape, color);
            }
            run = run with { Columns = run.Columns + cell.Width };
        }
        Draw(context, run, at);
    }

    private void Draw(DrawingContext context, Run run, Point at)
    {
        if (run.Columns == 0)
        {
            return;
        }
        var brush = brushes.Get(run.Color);
        var place = at.WithX(at.X + (run.Start * font.Width));
        if (run.Shape == 0)
        {
            var width = run.Columns * font.Width;
            context.FillRectangle(
                brush,
                new Rect(place.X, place.Y + font.UnderlineTop, width, font.Line)
            );
            return;
        }
        for (var left = run.Columns; left > 0; )
        {
            var columns = 1 << BitOperations.Log2((uint)left);
            if (!_figures.TryGetValue((run.Shape, columns), out var figure))
            {
                figure = Figure(run.Shape, columns);
                _figures.Add((run.Shape, columns), figure);
            }
            using (context.PushTransform(Matrix.CreateTranslation(place)))
            {
                context.DrawGeometry(brush, null, figure);
            }
            place = place.WithX(place.X + (columns * font.Width));
            left -= columns;
        }
    }

    private StreamGeometry Figure(TerminalStyle shape, int columns)
    {
        var figure = new StreamGeometry();
        using var drawing = figure.Open();
        foreach (var box in Boxes(shape, font.PixelWidth, font.PixelHeight, Top, font.PixelLine))
        {
            // The boxes of a line over the whole cell join.
            var isWhole = box.Width == font.PixelWidth;
            for (var column = 0; column < (isWhole ? 1 : columns); column++)
            {
                Add(
                    drawing,
                    box.X + (column * font.PixelWidth),
                    box.Y,
                    isWhole ? columns * font.PixelWidth : box.Width,
                    box.Height
                );
            }
        }
        return figure;
    }

    private int Top => (int)Math.Round(font.UnderlineTop * font.Scaling);

    private void Add(StreamGeometryContext drawing, int x, int y, int width, int height)
    {
        drawing.BeginFigure(Corner(x, y), isFilled: true);
        drawing.LineTo(Corner(x + width, y));
        drawing.LineTo(Corner(x + width, y + height));
        drawing.LineTo(Corner(x, y + height));
        drawing.EndFigure(isClosed: true);
    }

    private Point Corner(int x, int y) => new(x / font.Scaling, y / font.Scaling);

    /// <summary>Returns the pixels of a shape in one cell as boxes that do not overlap.</summary>
    /// <param name="shape">The shape.</param>
    /// <param name="width">The width of a cell in pixels.</param>
    /// <param name="height">Its height.</param>
    /// <param name="top">Where a single underline starts.</param>
    /// <param name="line">The thickness of a line.</param>
    internal static IReadOnlyList<PixelRect> Boxes(
        TerminalStyle shape,
        int width,
        int height,
        int top,
        int line
    )
    {
        switch (shape)
        {
            case TerminalStyle.DoubleUnderline:
            {
                // In a very low row the lines are thinner, so that a gap stays between them.
                var thin = Math.Min(line, height / 3);
                if (thin == 0)
                {
                    return [new(0, top, width, line)];
                }
                var first = Highest(3 * thin);
                return [new(0, first, width, thin), new(0, first + (2 * thin), width, thin)];
            }
            case TerminalStyle.CurlyUnderline:
                return Wave();
            case TerminalStyle.DottedUnderline:
            {
                var count = Math.Max(1, width / (2 * line));
                return
                [
                    .. Enumerable
                        .Range(0, count)
                        .Select(dot => new PixelRect(
                            dot * width / count,
                            top,
                            Math.Min(line, width),
                            line
                        )),
                ];
            }
            default:
                return [new(0, top, Math.Max(1, width - Math.Max(1, width / 3)), line)];
        }

        int Highest(int needed) => Math.Max(0, Math.Min(top, height - needed));

        // One wave in a cell, from its highest point to its highest point.
        List<PixelRect> Wave()
        {
            var travel = Math.Clamp(height - line, 0, Math.Max(2, (int)Math.Round(width / 4.0)));
            var first = Highest(travel + line);
            var boxes = new List<PixelRect>();
            for (var x = 0; x < width; x++)
            {
                var turn = Math.Cos(2 * Math.PI * (x + 0.5) / width);
                var y = first + (int)Math.Round(travel * (1 - turn) / 2);
                if (boxes.Count > 0 && boxes[^1].Y == y)
                {
                    boxes[^1] = boxes[^1].WithWidth(boxes[^1].Width + 1);
                }
                else
                {
                    boxes.Add(new PixelRect(x, y, 1, line));
                }
            }
            return boxes;
        }
    }

    private readonly record struct Run(int Start, int Columns, TerminalStyle Shape, Rgb Color)
    {
        internal int End => Start + Columns;
    }
}
