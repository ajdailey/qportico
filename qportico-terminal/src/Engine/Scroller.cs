namespace QPortico.Terminal.Engine;

/// <summary>Moves rows and columns inside the margins.</summary>
/// <param name="screen">The screen.</param>
/// <param name="budget">Counts the cells moved.</param>
internal sealed class Scroller(Screen screen, WorkBudget budget)
{
    private CellStyle Erased => screen.Style.Erased;

    /// <summary>
    /// Moves the cursor to the next row. At the bottom margin the region scrolls instead, if the
    /// cursor is between the left and right margins.
    /// </summary>
    /// <param name="continues">
    /// True when the text goes on in the next row. It is recorded only for whole rows.
    /// </param>
    /// <param name="rows">
    /// As many rows follow at once, this one included. Between left and right margins they scroll
    /// together: a sequence of a few bytes can fill hundreds, and each time all cells move.
    /// </param>
    internal void Index(bool continues = false, int rows = 1)
    {
        var margins = screen.Margins;
        if (screen.Line == margins.Bottom)
        {
            if (margins.HasColumn(screen.Column))
            {
                rows = Math.Min(rows, margins.Bottom + 1 - margins.Top);
                MoveUp(margins.Top, rows, continues);
                screen.MoveTo(screen.Line + 1 - rows, screen.Column);
            }
        }
        else if (screen.Line < screen.Lines - 1)
        {
            screen.Row.Wrapped |= continues;
            screen.MoveTo(screen.Line + 1, screen.Column);
        }
        screen.PendingWrap = false;
    }

    /// <summary>The same upwards.</summary>
    internal void ReverseIndex()
    {
        var margins = screen.Margins;
        if (screen.Line == margins.Top)
        {
            if (margins.HasColumn(screen.Column))
            {
                MoveDown(margins.Top, 1);
            }
        }
        else if (screen.Line > 0)
        {
            screen.MoveTo(screen.Line - 1, screen.Column);
        }
        screen.PendingWrap = false;
    }

    /// <summary>Scrolls the region up.</summary>
    /// <param name="count">The rows.</param>
    internal void Up(int count) => MoveUp(screen.Margins.Top, count);

    /// <summary>Scrolls the region down.</summary>
    /// <param name="count">The rows.</param>
    internal void Down(int count) => MoveDown(screen.Margins.Top, count);

    /// <summary>Inserts blank rows at the cursor, if it is inside the margins.</summary>
    /// <param name="count">The rows.</param>
    internal void InsertRows(int count)
    {
        if (screen.IsInMargins)
        {
            MoveDown(screen.Line, count);
            screen.Return();
        }
    }

    /// <summary>
    /// Deletes rows at the cursor, if it is inside the margins. Those deleted from the first row of
    /// the screen on go to the scrollback, as in xterm.
    /// </summary>
    /// <param name="count">The rows.</param>
    internal void DeleteRows(int count)
    {
        if (screen.IsInMargins)
        {
            MoveUp(screen.Line, count);
            screen.Return();
        }
    }

    /// <summary>
    /// Inserts blank columns in all rows of the region, if the cursor is inside the margins.
    /// </summary>
    /// <param name="count">The columns.</param>
    /// <param name="atCursor">True to start at the cursor, not at the left margin.</param>
    internal void InsertColumns(int count, bool atCursor) => MoveColumns(count, atCursor, true);

    /// <summary>Deletes columns in the same way.</summary>
    /// <param name="count">The columns.</param>
    /// <param name="atCursor">True to start at the cursor, not at the left margin.</param>
    internal void DeleteColumns(int count, bool atCursor) => MoveColumns(count, atCursor, false);

    /// <summary>Moves left; at the left margin the region scrolls right instead.</summary>
    internal void BackIndex()
    {
        if (screen.Column == screen.Margins.Left)
        {
            InsertColumns(1, atCursor: true);
        }
        else
        {
            screen.MoveTo(screen.Line, screen.Column - 1);
        }
    }

    /// <summary>Moves right; at the right margin the region scrolls left instead.</summary>
    internal void ForwardIndex()
    {
        if (screen.Column == screen.Margins.Right)
        {
            DeleteColumns(1, atCursor: false);
        }
        else if (screen.Column < screen.Columns - 1)
        {
            screen.MoveTo(screen.Line, screen.Column + 1);
        }
    }

    private void MoveColumns(int count, bool atCursor, bool insert)
    {
        if (!screen.IsInMargins)
        {
            return;
        }
        var margins = screen.Margins;
        var from = atCursor ? screen.Column : margins.Left;
        var end = margins.Right + 1;
        count = Math.Min(count, end - from);
        for (var line = margins.Top; line <= margins.Bottom; line++)
        {
            if (insert)
            {
                screen.Rows[line].Insert(from, end, count, Erased);
            }
            else
            {
                screen.Rows[line].Delete(from, end, count, Erased);
            }
        }
        budget.Add(
            (margins.Bottom + 1 - margins.Top) * (WorkBudget.Edit * end + WorkBudget.SlowRow)
        );
    }

    private void MoveUp(int top, int count, bool continues = false)
    {
        var (bottom, rows) = (screen.Margins.Bottom, screen.Rows);
        count = Math.Min(count, bottom + 1 - top);
        if (screen.HasFullWidth)
        {
            var work = rows.MoveUp(top, bottom, count, Erased, continues);
            budget.Add(count * WorkBudget.Row + bottom - top + work);
            return;
        }
        Cut(top);
        for (var line = top; line <= bottom - count; line++)
        {
            rows[line].Copy(rows[line + count], screen.Margins.Left, screen.Margins.Right + 1);
        }
        Erase(bottom + 1 - count, bottom);
    }

    private void MoveDown(int top, int count)
    {
        var (bottom, rows) = (screen.Margins.Bottom, screen.Rows);
        count = Math.Min(count, bottom + 1 - top);
        if (screen.HasFullWidth)
        {
            rows.MoveDown(top, bottom, count, Erased);
            budget.Add(count * WorkBudget.Row + bottom - top);
            return;
        }
        Cut(top);
        for (var line = bottom; line >= top + count; line--)
        {
            rows[line].Copy(rows[line - count], screen.Margins.Left, screen.Margins.Right + 1);
        }
        Erase(top, top + count - 1);
    }

    /// <summary>
    /// Cuts the rows from <paramref name="top"/> on at the left and right margins. Only parts of
    /// them move, so their text goes on in no other row. A row stores its cells from the first one
    /// on, so all up to the right margin count as work.
    /// </summary>
    private void Cut(int top)
    {
        var margins = screen.Margins;
        screen.Rows.Detach(top);
        for (var line = top; line <= margins.Bottom; line++)
        {
            var row = screen.Rows[line];
            row.Split(margins.Left, Erased);
            row.Split(margins.Right + 1, Erased);
            row.Wrapped = false;
        }
        budget.Add((margins.Bottom + 1 - top) * (margins.Right + 1 + WorkBudget.SlowRow));
    }

    private void Erase(int first, int last)
    {
        for (var line = first; line <= last; line++)
        {
            screen.Rows[line].Erase(screen.Margins.Left, screen.Margins.Right + 1, Erased);
        }
    }
}
