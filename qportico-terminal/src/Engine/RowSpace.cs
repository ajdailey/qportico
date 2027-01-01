namespace QPortico.Terminal.Engine;

/// <summary>
/// The rows a user can see: the screen that shows and, above the main one, the scrollback. A row's
/// number stays while output scrolls it, until a new width gives all rows new numbers.
/// </summary>
/// <param name="screen">The screen.</param>
internal sealed class RowSpace(Screen screen)
{
    /// <summary>The number of the oldest row.</summary>
    internal long First => screen.IsAlternate ? Live : screen.Scrollback.First;

    /// <summary>The number of the first row on the screen.</summary>
    internal long Live => screen.Rows.First;

    /// <summary>The number after the one of the last row.</summary>
    internal long End => Live + screen.Lines;

    /// <summary>Shows a row.</summary>
    /// <param name="number">The number, from <see cref="First"/> to below <see cref="End"/>.</param>
    /// <param name="view">Receives the row.</param>
    internal void Read(long number, RowView view)
    {
        if (number >= Live)
        {
            view.Show(screen.Rows[(int)(number - Live)], screen.Text);
        }
        else
        {
            view.Show(screen.Scrollback.PageOf(number), number);
        }
    }

    /// <summary>
    /// Tells whether a row's text goes on in the next one. A stored row that is wider than the screen
    /// does not: its end does not show, so joining the two would give text nobody saw.
    /// </summary>
    /// <param name="number">The number; one without a row gives false.</param>
    internal bool Continues(long number)
    {
        if (number < First || number >= End - 1)
        {
            return false;
        }
        if (number >= Live)
        {
            return screen.Rows[(int)(number - Live)].Wrapped;
        }
        var page = screen.Scrollback.PageOf(number);
        return page.Columns <= screen.Columns && (page[number][0] & PackedRow.Wrapped) != 0;
    }
}
