using System.Collections;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>
/// Draws the pictures of a frame over the backgrounds of their cells, and the selection over them. Nothing is
/// drawn outside the cells of a picture. A picture without a bitmap shows as an empty frame. For the UI thread.
/// </summary>
/// <param name="font">The font, which gives the size of a cell.</param>
/// <param name="pictures">The bitmaps.</param>
internal sealed class PicturePainter(CellFont font, PictureCache pictures)
{
    /// <summary>The line around an empty frame; it stands out from light and dark backgrounds.</summary>
    internal static readonly Rgb Neutral = new(0x808080);

    private readonly ImmutablePen _line = new(
        new ImmutableSolidColorBrush(Color.FromRgb(Neutral.R, Neutral.G, Neutral.B)),
        font.Line
    );
    private readonly BrushCache _half = new(opacity: 0.5);

    /// <summary>Draws the pictures.</summary>
    /// <param name="context">Where to draw.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="look">The color of the selection.</param>
    /// <param name="origin">The place of the first cell, on a pixel.</param>
    internal void Draw(DrawingContext context, TerminalFrame frame, TerminalLook look, Point origin)
    {
        if (frame.Pictures.IsEmpty)
        {
            return;
        }
        foreach (var place in frame.Pictures)
        {
            var cells = Cells(origin, place.Column, place.Row, place.Columns, place.Rows);
            if (place.Picture is { } picture && pictures.Find(picture) is { } bitmap)
            {
                DrawPart(context, picture, bitmap, place, cells);
            }
            else
            {
                DrawFrame(context, cells);
            }
        }
        DrawWithoutPlace(context, frame, origin);
        DrawSelection(context, frame, look, origin);
    }

    private void DrawPart(
        DrawingContext context,
        TerminalPicture picture,
        Bitmap bitmap,
        PicturePlace place,
        Rect cells
    )
    {
        var cell = picture.Cell;
        var (left, top) = (place.FromColumn * cell.Width, place.FromRow * cell.Height);
        var width = Math.Min(place.Columns * cell.Width, picture.Width - left);
        var height = Math.Min(place.Rows * cell.Height, picture.Height - top);
        if (width <= 0 || height <= 0)
        {
            return;
        }
        var isSameSize = cell == font.Pixels;
        using var clip = context.PushClip(cells);
        using var options = context.PushRenderOptions(
            new RenderOptions
            {
                BitmapInterpolationMode = isSameSize
                    ? BitmapInterpolationMode.None
                    : BitmapInterpolationMode.MediumQuality,
            }
        );
        context.DrawImage(
            bitmap,
            new Rect(left, top, width, height),
            new Rect(
                cells.X,
                cells.Y,
                width * font.Width / cell.Width,
                height * font.Height / cell.Height
            )
        );
    }

    /// <summary>Draws a frame for each run of cells past the most places a frame can list.</summary>
    private void DrawWithoutPlace(DrawingContext context, TerminalFrame frame, Point origin)
    {
        var listed = frame.Pictures.Sum(place => (long)place.Columns * place.Rows);
        var marked = 0L;
        foreach (ref readonly var cell in frame.Cells.Span)
        {
            marked += IsPicture(cell) ? 1 : 0;
        }
        if (marked <= listed)
        {
            return;
        }
        var covered = new BitArray(frame.Cells.Length);
        foreach (var place in frame.Pictures)
        {
            for (var row = place.Row; row < place.Row + place.Rows; row++)
            {
                for (var column = place.Column; column < place.Column + place.Columns; column++)
                {
                    covered[(row * frame.Size.Columns) + column] = true;
                }
            }
        }
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            var first = row * frame.Size.Columns;
            foreach (
                var (column, columns) in Runs(frame, row, (cell, at) =>
                    IsPicture(cell) && !covered[first + at]
                )
            )
            {
                DrawFrame(context, Cells(origin, column, row, columns, 1));
            }
        }
    }

    private void DrawSelection(
        DrawingContext context,
        TerminalFrame frame,
        TerminalLook look,
        Point origin
    )
    {
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            foreach (
                var (column, columns) in Runs(frame, row, (cell, _) =>
                    cell.Selected && IsPicture(cell)
                )
            )
            {
                context.FillRectangle(
                    _half.Get(look.Selection),
                    Cells(origin, column, row, columns, 1)
                );
            }
        }
    }

    /// <summary>Returns the runs of cells of a row that meet a condition.</summary>
    private static IEnumerable<(int Column, int Columns)> Runs(
        TerminalFrame frame,
        int row,
        Func<TerminalCell, int, bool> condition
    )
    {
        var start = 0;
        for (var column = 0; column <= frame.Size.Columns; column++)
        {
            if (column == frame.Size.Columns || !condition(frame.Row(row)[column], column))
            {
                if (column > start)
                {
                    yield return (start, column - start);
                }
                start = column + 1;
            }
        }
    }

    private void DrawFrame(DrawingContext context, Rect cells) =>
        context.DrawRectangle(_line, cells.Deflate(font.Line / 2));

    private Rect Cells(Point origin, int column, int row, int columns, int rows) =>
        new(
            origin.X + (column * font.Width),
            origin.Y + (row * font.Height),
            columns * font.Width,
            rows * font.Height
        );

    private static bool IsPicture(in TerminalCell cell) =>
        (cell.Style & TerminalStyle.Picture) != 0;
}
