namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// A second, simple implementation of a screen with pictures, for comparison. Each cell has its own
/// pixels, so there are no numbers, no shared memory and no limits, and a picture moves one row at a
/// time. Text never wraps: the caller keeps it within the row.
/// </summary>
/// <param name="columns">The columns.</param>
/// <param name="lines">The rows.</param>
internal sealed class PictureModel(int columns, int lines)
{
    /// <summary>The side of a cell in pixels.</summary>
    internal const int Side = 4;

    private List<Cell[]> _main = Blank(columns, lines);
    private List<Cell[]> _other = Blank(columns, lines);

    /// <summary>The rows above the main screen.</summary>
    internal List<Cell[]> Kept { get; private set; } = [];

    /// <summary>The rows that show.</summary>
    internal List<Cell[]> Rows => IsAlternate ? _other : _main;

    internal int Columns { get; private set; } = columns;

    internal int Lines { get; private set; } = lines;

    internal bool IsAlternate { get; set; }

    /// <summary>Mode ?80.</summary>
    internal bool StartsAtTop { get; set; }

    /// <summary>Mode ?8452.</summary>
    internal bool EndsAfter { get; set; }

    internal int Line { get; private set; }

    internal int Column { get; private set; }

    internal (int Top, int Bottom, int Left, int Right) Margins { get; set; } =
        (0, lines - 1, 0, columns - 1);

    /// <summary>The columns from the cursor on that text and pictures can use.</summary>
    internal int Room => (Column <= Margins.Right ? Margins.Right + 1 : Columns) - Column;

    private bool IsInMargins => IsInColumns && Line >= Margins.Top && Line <= Margins.Bottom;

    private bool IsInColumns => Column >= Margins.Left && Column <= Margins.Right;

    internal static List<Cell[]> Blank(int columns, int lines) =>
        [.. Enumerable.Range(0, lines).Select(_ => new Cell[columns])];

    internal void MoveTo(int line, int column) => (Line, Column) = (line, column);

    internal void Print(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            Rows[Line][Column + i] = new Cell(text[i], null);
        }
    }

    internal void Erase(int line, int from, int to) => Array.Clear(Rows[line], from, to - from);

    internal void EraseRows(int from, int to)
    {
        for (var line = from; line < to; line++)
        {
            Erase(line, 0, Columns);
        }
    }

    internal void InsertCells(int count)
    {
        if (IsInColumns)
        {
            MoveRight(Line, count);
        }
    }

    internal void DeleteCells(int count)
    {
        if (IsInColumns)
        {
            MoveLeft(Line, count);
        }
    }

    internal void MoveColumns(int count, bool insert)
    {
        for (var line = Margins.Top; IsInMargins && line <= Margins.Bottom; line++)
        {
            if (insert)
            {
                MoveRight(line, count);
            }
            else
            {
                MoveLeft(line, count);
            }
        }
    }

    internal void InsertRows(int count)
    {
        if (IsInMargins)
        {
            Down(Line, count);
            Column = Margins.Left;
        }
    }

    internal void DeleteRows(int count)
    {
        if (IsInMargins)
        {
            Up(Line, count);
            Column = Margins.Left;
        }
    }

    internal void Up(int top, int count)
    {
        for (; count > 0; count--)
        {
            if (top == 0 && Margins.Left == 0 && Margins.Right == Columns - 1 && !IsAlternate)
            {
                Kept.Add([.. Rows[0]]);
            }
            for (var line = top; line <= Margins.Bottom; line++)
            {
                CopyRow(line + 1, line);
            }
        }
    }

    internal void Down(int top, int count)
    {
        for (; count > 0; count--)
        {
            for (var line = Margins.Bottom; line >= top; line--)
            {
                CopyRow(line == top ? int.MaxValue : line - 1, line);
            }
        }
    }

    /// <summary>A line feed. False when nothing moved.</summary>
    internal bool Feed()
    {
        if (Line == Margins.Bottom)
        {
            if (!IsInColumns)
            {
                return false;
            }
            Up(Margins.Top, 1);
            return true;
        }
        if (Line == Lines - 1)
        {
            return false;
        }
        Line++;
        return true;
    }

    /// <summary>Places a picture row by row.</summary>
    /// <param name="pixels">The rows of pixels, 0 for a transparent one.</param>
    /// <returns>True when a wrap is pending after it.</returns>
    internal bool Place(uint[][] pixels)
    {
        var all = (pixels[0].Length + Side - 1) / Side;
        if (StartsAtTop)
        {
            for (var row = 0; row < Lines && row * Side < pixels.Length; row++)
            {
                PlaceRow(pixels, row, (row, 0), Math.Min(all, Columns));
            }
            return false;
        }
        var width = Math.Min(all, Room);
        var isAtEdge = EndsAfter && width == Room;
        for (var row = 0; row * Side < pixels.Length && (row == 0 || Feed()); row++)
        {
            PlaceRow(pixels, row, (Line, Column), width);
        }
        Column += EndsAfter ? width - (isAtEdge ? 1 : 0) : 0;
        return isAtEdge;
    }

    private void PlaceRow(uint[][] pixels, int row, (int Line, int Column) place, int width)
    {
        for (var column = 0; column < width; column++)
        {
            var cell = new uint[Side * Side];
            for (var i = 0; i < cell.Length; i++)
            {
                var (x, y) = (column * Side + i % Side, row * Side + i / Side);
                cell[i] = y < pixels.Length && x < pixels[y].Length ? pixels[y][x] : 0;
            }
            if (cell.All(pixel => pixel == 0))
            {
                continue;
            }
            ref var target = ref Rows[place.Line][place.Column + column];
            var old = target.Pixels;
            target = new Cell('\0', [.. cell.Select((p, i) => p != 0 ? p : old?[i] ?? 0)]);
        }
    }

    internal void ClearKept() => Kept.Clear();

    internal void Reset()
    {
        (_main, _other) = (Blank(Columns, Lines), Blank(Columns, Lines));
        IsAlternate = StartsAtTop = EndsAfter = false;
        Kept.Clear();
        Margins = (0, Lines - 1, 0, Columns - 1);
        MoveTo(0, 0);
    }

    /// <summary>
    /// Changes the size while the main screen shows and the cursor is at its end, so that no row is
    /// lost.
    /// </summary>
    /// <param name="columns">The columns.</param>
    /// <param name="lines">The rows.</param>
    /// <param name="kept">The rows that the engine now has above the screen.</param>
    internal void Resize(int columns, int lines, int kept)
    {
        var all = columns == Columns ? Kept.Concat(_main) : Kept.Concat(_main).SelectMany(Wrap);
        var rows = all.ToList();
        // Blank rows at the end can go or come.
        while (rows.Count > kept + lines && rows[^1].All(cell => cell == default))
        {
            rows.RemoveAt(rows.Count - 1);
        }
        Assert.InRange(rows.Count, kept, kept + lines);
        rows.AddRange(Blank(columns, kept + lines - rows.Count));
        (Kept, _main) = (rows[..kept], rows[kept..]);
        var other = Blank(columns, lines);
        for (var line = 0; line < Math.Min(lines, Lines); line++)
        {
            _other[line].AsSpan(0, Math.Min(columns, Columns)).CopyTo(other[line]);
        }
        (_other, Columns, Lines) = (other, columns, lines);
        Margins = (0, lines - 1, 0, columns - 1);

        IEnumerable<Cell[]> Wrap(Cell[] row)
        {
            var used = Array.FindLastIndex(row, cell => cell.Text != '\0') + 1;
            for (var from = 0; from == 0 || from < used; from += columns)
            {
                var next = new Cell[columns];
                for (var column = 0; column < columns && from + column < row.Length; column++)
                {
                    var cell = row[from + column];
                    // Pictures stay in the first row.
                    next[column] = from == 0 ? cell : cell with { Pixels = null };
                }
                yield return next;
            }
        }
    }

    private void MoveRight(int line, int count)
    {
        var row = Rows[line];
        for (var column = Margins.Right; column >= Column; column--)
        {
            row[column] = column - count >= Column ? row[column - count] : default;
        }
    }

    private void MoveLeft(int line, int count)
    {
        var row = Rows[line];
        for (var column = Column; column <= Margins.Right; column++)
        {
            row[column] = column + count <= Margins.Right ? row[column + count] : default;
        }
    }

    private void CopyRow(int from, int to)
    {
        for (var column = Margins.Left; column <= Margins.Right; column++)
        {
            Rows[to][column] = from <= Margins.Bottom ? Rows[from][column] : default;
        }
    }

    /// <summary>A cell: a letter or 0, and its pixels or null.</summary>
    internal readonly record struct Cell(char Text, uint[]? Pixels);
}
