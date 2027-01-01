namespace QPortico.Terminal.Engine;

/// <summary>
/// Erases cells and edits within a row. Every change ends a pending wrap. Erased cells keep only
/// the background of the current style.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="budget">Counts the cells changed.</param>
internal sealed class Eraser(Screen screen, WorkBudget budget)
{
    private CellStyle Erased => screen.Style.Erased;

    /// <summary>Erases from the cursor to the end of its row.</summary>
    internal void RestOfRow() => InRow(screen.Column, screen.Columns);

    /// <summary>Erases from the start of the cursor's row to the cursor.</summary>
    internal void StartOfRow() => InRow(0, screen.Column + 1);

    /// <summary>Erases the cursor's row.</summary>
    internal void WholeRow() => InRow(0, screen.Columns);

    /// <summary>Erases from the cursor to the end of the screen.</summary>
    internal void Below()
    {
        RestOfRow();
        Rows(screen.Line + 1, screen.Lines);
    }

    /// <summary>Erases from the start of the screen to the cursor.</summary>
    internal void Above()
    {
        Rows(0, screen.Line);
        StartOfRow();
    }

    /// <summary>Erases the screen.</summary>
    internal void All()
    {
        Rows(0, screen.Lines);
        screen.PendingWrap = false;
    }

    /// <summary>Erases the screen for a change between the screens. A pending wrap stays.</summary>
    internal void Clear() => Rows(0, screen.Lines);

    /// <summary>Erases cells from the cursor on, also past the right margin.</summary>
    /// <param name="count">The cells.</param>
    internal void Cells(int count) =>
        InRow(screen.Column, Math.Min(screen.Column + count, screen.Columns));

    /// <summary>
    /// Inserts blank cells at the cursor, if it is between the left and right margins.
    /// </summary>
    /// <param name="count">The cells.</param>
    internal void InsertCells(int count)
    {
        if (Room() is > 0 and var room)
        {
            var end = screen.Column + room;
            screen.Row.Insert(screen.Column, end, Math.Min(count, room), Erased);
        }
    }

    /// <summary>Deletes cells at the cursor, if it is between the left and right margins.</summary>
    /// <param name="count">The cells.</param>
    internal void DeleteCells(int count)
    {
        if (Room() is > 0 and var room)
        {
            var end = screen.Column + room;
            screen.Row.Delete(screen.Column, end, Math.Min(count, room), Erased);
        }
    }

    /// <summary>
    /// Fills the screen with the letter E without a style, removes the margins and moves the cursor
    /// to the first position.
    /// </summary>
    internal void Align()
    {
        screen.RemoveMargins();
        screen.Rows.Detach(0);
        for (var line = 0; line < screen.Lines; line++)
        {
            screen.Rows[line].Fill(default, 'E' | CellText.NarrowText);
        }
        budget.Add(screen.Lines * WorkBudget.Row);
        screen.MoveTo(0, 0);
    }

    /// <summary>The cells from the cursor to the right margin, 0 outside the margins.</summary>
    private int Room()
    {
        if (!screen.Margins.HasColumn(screen.Column))
        {
            return 0;
        }
        screen.PendingWrap = false;
        budget.Add(WorkBudget.Edit * screen.Columns);
        return screen.Margins.Right + 1 - screen.Column;
    }

    private void InRow(int from, int to)
    {
        screen.PendingWrap = false;
        screen.Row.Erase(from, to, Erased);
        if (from == 0 && to == screen.Columns)
        {
            screen.Rows.Detach(screen.Line);
        }
        budget.Add(WorkBudget.Row + to - from);
    }

    private void Rows(int from, int to)
    {
        if (from >= to)
        {
            return;
        }
        screen.Rows.Detach(from);
        for (var line = from; line < to; line++)
        {
            screen.Rows[line].Fill(Erased);
        }
        budget.Add((to - from) * WorkBudget.Row);
    }
}
