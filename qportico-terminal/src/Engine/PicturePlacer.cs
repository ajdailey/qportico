using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Puts pictures into cells, from the cursor's cell on to the right and down. A picture is cut at the
/// right margin and scrolls the region as line feeds do. The cursor ends in its last row, in the column
/// where it started. Two modes change that: <see cref="Mode.PictureAtTop"/> and
/// <see cref="Mode.CursorAfterPicture"/>.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="scroller">Scrolls when a picture reaches the bottom margin.</param>
/// <param name="modes">Tell whether a picture starts at the top left, and where the cursor goes.</param>
/// <param name="store">Keeps the pictures.</param>
/// <param name="budget">Counts the cells.</param>
internal sealed class PicturePlacer(
    Screen screen,
    Scroller scroller,
    ModeSet modes,
    PictureStore store,
    WorkBudget budget
) : IPictureReceiver
{
    private CellPixels _cell = CellPixels.Standard;
    private PicturePart[] _parts = [];

    /// <summary>The size of a cell for later pictures. Those there are keep theirs.</summary>
    internal CellPixels Cell
    {
        get => _cell;
        set => _cell = value.Limited();
    }

    /// <inheritdoc/>
    public int MostWidth => Math.Min(Room * Cell.Width, SixelCanvas.MostSide);

    /// <summary>The columns from the picture's first one to the right margin or edge.</summary>
    private int Room =>
        modes[Mode.PictureAtTop] ? screen.Columns : screen.LastTextColumn + 1 - screen.Column;

    /// <inheritdoc/>
    /// <remarks>Rows of the scrollback go when the pages and the pictures need too much together.</remarks>
    public bool TryTake(int bytes)
    {
        if (!store.TryTake(bytes))
        {
            return false;
        }
        screen.Scrollback.MakeRoom();
        return true;
    }

    /// <inheritdoc/>
    public void Drop() => store.Drop();

    /// <inheritdoc/>
    public void Receive(DecodedPicture picture)
    {
        var number = store.Add(picture, Cell);
        if (number == 0)
        {
            return;
        }
        var older = new OlderPixels(picture, Cell, store, this, budget);
        var rows = Cells(picture.Height, Cell.Height);
        var columns = Math.Min(Cells(picture.Width, Cell.Width), Room);
        if (modes[Mode.PictureAtTop])
        {
            PlaceRows(picture, number, older, (0, 0), 0, Math.Min(rows, screen.Lines), columns);
        }
        else
        {
            PlaceAtCursor(picture, number, older, rows, columns);
        }
        older.End();
        store.EndPlacing();
    }

    /// <summary>Scrolls where necessary, and moves the cursor.</summary>
    private void PlaceAtCursor(
        DecodedPicture picture,
        uint number,
        OlderPixels older,
        int rows,
        int columns
    )
    {
        var (left, isWaiting) = (screen.Column, screen.PendingWrap);
        for (var row = 0; ; )
        {
            var margins = screen.Margins;
            var last = screen.Line <= margins.Bottom ? margins.Bottom : screen.Lines - 1;
            var count = Math.Min(rows - row, last + 1 - screen.Line);
            PlaceRows(picture, number, older, (screen.Line, left), row, count, columns);
            row += count;
            screen.MoveTo(screen.Line + count - 1, left);
            if (row == rows || last != margins.Bottom || !margins.HasColumn(left))
            {
                break;
            }
            scroller.Index(rows: rows - row);
        }
        if (modes[Mode.CursorAfterPicture])
        {
            screen.Advance(left + columns, screen.LastTextColumn);
        }
        else
        {
            screen.PendingWrap = isWaiting;
        }
    }

    private void PlaceRows(
        DecodedPicture picture,
        uint number,
        OlderPixels older,
        (int Line, int Column) place,
        int row,
        int count,
        int columns
    )
    {
        for (var line = 0; line < count; line++)
        {
            PlaceRow(
                picture,
                number,
                older,
                (place.Line + line, place.Column),
                row + line,
                columns
            );
        }
    }

    private static int Cells(int pixels, int size) => (pixels + size - 1) / size;

    /// <summary>
    /// Covers the cells of one row in which the picture has a painted pixel. The others keep what they
    /// show.
    /// </summary>
    private void PlaceRow(
        DecodedPicture picture,
        uint number,
        OlderPixels older,
        (int Line, int Column) place,
        int row,
        int columns
    )
    {
        budget.Add(WorkBudget.SlowRow + WorkBudget.PictureCell * columns);
        if (_parts.Length < columns)
        {
            _parts = new PicturePart[columns];
        }
        var target = screen.Rows[place.Line];
        var count = 0;
        for (var column = 0; column <= columns; column++)
        {
            if (column < columns && IsPainted(picture, column, row))
            {
                _parts[count++] = new PicturePart(number, (ushort)column, (ushort)row);
                if (
                    !picture.IsMissing
                    && target.PartAt(place.Column + column) is { Picture: not 0 } part
                )
                {
                    older.Add(column, row, part);
                }
            }
            else if (count > 0)
            {
                target.Cover(place.Column + column - count, _parts.AsSpan(0, count), store);
                if (count == screen.Columns)
                {
                    screen.Rows.Detach(place.Line);
                }
                count = 0;
            }
        }
    }

    /// <summary>A picture without pixels shows an empty frame, which has no holes.</summary>
    private bool IsPainted(DecodedPicture picture, int column, int row) =>
        picture.IsMissing || picture.IsPainted(column * Cell.Width, row * Cell.Height, Cell);
}
