using QPortico.Core.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>Builds frames.</summary>
internal static class Frames
{
    internal static readonly Rgb Text = new(0x000000);

    internal static readonly Rgb Paper = new(0xffffff);

    internal static readonly Rgb Red = new(0xff0000);

    /// <summary>
    /// Returns a frame with rows of one-cell characters; <c>|</c> after a character makes it wide.
    /// </summary>
    internal static TerminalFrame Of(TerminalSize size, params string[] rows)
    {
        var cells = new TerminalCell[size.Columns * size.Rows];
        Array.Fill(cells, new TerminalCell(null, 1, Text, Paper, TerminalStyle.None, false));
        for (var row = 0; row < rows.Length; row++)
        {
            for (var column = 0; column < rows[row].Length; column++)
            {
                ref var cell = ref cells[(row * size.Columns) + column];
                if (rows[row][column] == '|')
                {
                    cells[(row * size.Columns) + column - 1] = cells[
                        (row * size.Columns) + column - 1
                    ] with
                    {
                        Width = 2,
                    };
                    cell = cell with { Width = 0 };
                }
                else if (rows[row][column] != ' ')
                {
                    cell = cell with { Text = rows[row][column].ToString() };
                }
            }
        }
        return new TerminalFrame(
            size,
            cells,
            new TerminalCursor(0, 0, false, CursorShape.Block, Red),
            Text,
            Paper,
            0,
            0,
            false,
            TerminalModes.None
        );
    }

    /// <summary>Returns a frame with a picture in a rectangle of cells.</summary>
    internal static TerminalFrame At(
        this TerminalFrame frame,
        TerminalPicture? picture,
        int column,
        int row,
        int columns,
        int rows,
        int fromColumn = 0,
        int fromRow = 0
    )
    {
        for (var i = 0; i < columns * rows; i++)
        {
            frame = frame.With(column + (i % columns), row + (i / columns), cell =>
                cell with
                {
                    Text = null,
                    Style = TerminalStyle.Picture,
                }
            );
        }
        return frame with
        {
            Pictures = frame.Pictures.Add(
                new PicturePlace(picture, column, row, columns, rows, fromColumn, fromRow)
            ),
        };
    }

    /// <summary>Returns a frame with one cell changed.</summary>
    internal static TerminalFrame With(
        this TerminalFrame frame,
        int column,
        int row,
        Func<TerminalCell, TerminalCell> change
    )
    {
        var cells = frame.Cells.ToArray();
        var index = (row * frame.Size.Columns) + column;
        cells[index] = change(cells[index]);
        return frame with { Cells = cells };
    }
}
