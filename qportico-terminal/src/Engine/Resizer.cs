using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Changes the size of a screen. The main screen and its scrollback are one text: a new width wraps
/// it again, and the screen then shows its end. The alternate screen is cut or extended, because
/// its program draws it again. In a very long text, the oldest rows keep their old width.
/// </summary>
/// <param name="screen">The screen.</param>
internal sealed class Resizer(Screen screen)
{
    /// <summary>
    /// The most work of one reflow: about the words of 32 bits read and those of the links written,
    /// and more for each row read or written.
    /// </summary>
    internal const int MostWork = 2_000_000;

    private const int WorkPerRow = 5;

    /// <summary>
    /// The cells that count as one more in a row with pictures, whose parts are read and written cell
    /// by cell.
    /// </summary>
    private const int CellsPerWork = 2;
    private const int WorkPerCluster = 16;

    private readonly RowView _view = new();
    private readonly RowText _text = new();

    /// <summary>Changes the size. The time depends on the length of the scrollback.</summary>
    /// <param name="size">The new size.</param>
    internal void Resize(TerminalSize size)
    {
        if ((size.Columns, size.Rows) == (screen.Columns, screen.Lines))
        {
            return;
        }
        var (pictures, oldMain, oldAlternate) = (
            screen.Pictures,
            screen.MainRows,
            screen.AlternateRows
        );
        pictures?.Hold();
        // Makes room for the rows that come back from the scrollback.
        if (screen.Clusters.Count > 0)
        {
            screen.Clusters.Sweep(screen);
        }
        screen.Links?.Sweep(screen);
        var shift = screen.IsAlternate ? Math.Max(0, screen.Line + 1 - size.Rows) : 0;
        var alternate = Cut(oldAlternate, size, shift);
        var (scrollback, main, cursor) = Wrap(size);
        if (screen.IsAlternate)
        {
            cursor = new TextPosition(
                screen.Line - shift,
                screen.PendingWrap
                    ? Math.Min(screen.Column + 1, size.Columns)
                    : Math.Min(screen.Column, size.Columns - 1)
            );
        }
        screen.Resize(size, scrollback, main, alternate, cursor);
        oldMain.Clear();
        oldAlternate?.Clear();
        pictures?.Release();
    }

    private static int Waiting(int column, bool pendingWrap) => column + (pendingWrap ? 1 : 0);

    private Grid? Cut(Grid? old, TerminalSize size, int shift)
    {
        if (old == null)
        {
            return null;
        }
        var rows = Grid.Blank(size.Columns, size.Rows);
        for (var line = 0; line < Math.Min(size.Rows, old.Lines - shift); line++)
        {
            var row = old[line + shift];
            var count = Math.Min(row.Columns, size.Columns);
            row.Compact();
            row.Split(count, row.FillStyle);
            rows[line].FillRest(row.FillStyle);
            rows[line].Append(row, 0, Math.Min(row.Used, count));
            rows[line].TakePictures(row, screen.Pictures);
            rows[line].Wrapped = row.Wrapped && size.Columns == row.Columns;
            rows[line].HasGap = row.HasGap;
            rows[line].IsPrompt = row.IsPrompt;
        }
        rows[^1].Wrapped = false;
        return new Grid(rows, old.First + shift)
        {
            Saved = Limit(old.Saved, old.Saved.Line - shift, size),
        };
    }

    /// <summary>Gives the main screen in another size with its scrollback and the cursor.</summary>
    private (Scrollback, Grid, TextPosition) Wrap(TerminalSize size)
    {
        var old = screen.MainRows;
        var top = old.First;
        var saved = old.Saved;
        // While the other screen shows, the program will return to the cursor it saved.
        var cursor =
            screen.IsAlternate && saved.IsSet
                ? new TextPosition(top + saved.Line, Waiting(saved.Column, saved.PendingWrap))
                : new TextPosition(
                    top + screen.Line,
                    Waiting(screen.Column, screen.PendingWrap && !screen.IsAlternate)
                );
        var last = top + LastLine(old, (int)(cursor.Row - top));
        Span<Reflow.Place> places =
        [
            new(cursor),
            new(new(top + saved.Line, Waiting(saved.Column, saved.PendingWrap))),
            new(new(top, 0)),
        ];

        var scrollback =
            size.Columns == screen.Columns
                ? Store(old, last, places)
                : WrapAgain(size, last, places);

        var end = scrollback.End;
        foreach (ref var place in places)
        {
            // A place below the text keeps its distance.
            place = place with
            {
                New = place.New
                    ?? new TextPosition(end - 1 + place.Old.Row - last, place.Old.Column),
            };
        }
        var (newCursor, newSaved, newTop) = (
            places[0].New!.Value,
            places[1].New!.Value,
            places[2].New!.Value.Row
        );
        // Text that filled the old screen to its end does so again; blank rows below it stay.
        var first = end - size.Rows;
        if (last < top + old.Lines - 1)
        {
            first = Math.Max(first, newTop);
        }
        first = Math.Min(first, newCursor.Row);
        // An old row of another width stays above the screen.
        first = Math.Max(first, scrollback.FirstOf(size.Columns));

        var rows = Take(scrollback, first, size);
        scrollback.Truncate(first);
        scrollback.Trim();
        var line = (int)Math.Clamp(newSaved.Row - first, 0, size.Rows - 1);
        var main = new Grid(rows, scrollback, screen.Text)
        {
            Saved = saved.IsSet
                ? Limit(saved with { Column = newSaved.Column }, line, size)
                : saved,
        };
        return (
            scrollback,
            main,
            newCursor with
            {
                Row = Math.Clamp(newCursor.Row - first, 0, size.Rows - 1),
            }
        );
    }

    /// <summary>The last row that is not blank or has the cursor.</summary>
    private static int LastLine(Grid rows, int cursor)
    {
        var line = rows.Lines - 1;
        for (; line > cursor; line--)
        {
            var row = rows[line];
            row.Compact();
            if (row.Used > 0 || !row.FillStyle.IsDefault || row.Pictures != null)
            {
                break;
            }
        }
        return line;
    }

    /// <summary>
    /// Adds the text on the screen to the scrollback as it is. Marks and links that are more than
    /// <see cref="MostWork"/> are left out, those of the first rows first.
    /// </summary>
    private Scrollback Store(Grid old, long last, Span<Reflow.Place> places)
    {
        foreach (ref var place in places)
        {
            place = place with { New = place.Old };
        }
        var top = old.First;
        var (start, _) = FirstOfScreen(screen.Columns, last);
        for (var number = top; number <= last; number++)
        {
            screen.Scrollback.Append(old[(int)(number - top)], screen.Text, number < start);
        }
        return screen.Scrollback;
    }

    /// <summary>Wraps the scrollback and the text on the screen for another width.</summary>
    private Scrollback WrapAgain(TerminalSize size, long last, Span<Reflow.Place> places)
    {
        var old = screen.Scrollback;
        var top = screen.MainRows.First;
        // The old numbers must not name rows of the new text.
        var target = new Scrollback(old.MostRows, old.Pool, top + screen.Lines);
        var reflow = new Reflow(target, size.Columns);
        var start = FirstToWrap(size.Columns, last);
        target.TakeOldest(old, Math.Min(start, old.End));
        if (start > top)
        {
            StoreOld(target, start, size.Columns, places);
        }
        for (var number = Math.Max(old.First, start); number <= last; number++)
        {
            if (number < top)
            {
                _view.Show(old.PageOf(number), number);
            }
            else
            {
                _view.Show(screen.MainRows[(int)(number - top)], screen.Text);
            }
            old.DropBefore(Math.Min(number + 1, top));
            reflow.Add(_view, number, places);
        }
        reflow.End();
        return target;
    }

    /// <summary>
    /// Stores the first rows of the screen in their old width, without marks and links beyond the
    /// limit of <see cref="Grid"/>.
    /// </summary>
    /// <param name="target">Receives them.</param>
    /// <param name="end">The first row that is wrapped instead.</param>
    /// <param name="columns">The new width.</param>
    /// <param name="places">Places in the old rows. Those in these rows become places there.</param>
    private void StoreOld(Scrollback target, long end, int columns, Span<Reflow.Place> places)
    {
        var (rows, work) = (screen.MainRows, 0);
        for (var number = rows.First; number < end; number++)
        {
            foreach (ref var place in places)
            {
                if (place.Old.Row == number)
                {
                    var column = Math.Min(place.Old.Column, columns - 1);
                    place = place with { New = new TextPosition(target.End, column) };
                }
            }
            var row = rows[(int)(number - rows.First)];
            work += target.Append(row, screen.Text, isPlain: work > Grid.MostWork);
        }
    }

    /// <summary>
    /// Finds the first row to wrap again: the last one, and as many before it as
    /// <see cref="MostWork"/> allows. More would delay the output, so older rows stay as they are.
    /// </summary>
    /// <param name="columns">The new width.</param>
    /// <param name="last">The last row with text.</param>
    private long FirstToWrap(int columns, long last)
    {
        var (first, work) = FirstOfScreen(columns, last);
        if (work < 0)
        {
            return first;
        }
        var old = screen.Scrollback;
        for (var number = old.End; number > old.First; )
        {
            var page = old.PageOf(number - 1);
            while (number > Math.Max(page.First, old.First))
            {
                number--;
                var packed = page[number];
                var rows = 1 + PackedRow.LeastRows(packed, columns);
                work -= page.Length(number) + (WorkPerRow + PackedRow.LinkWords(packed)) * rows;
                work -= PackedRow.PictureArea(packed).IsEmpty ? 0 : page.Columns / CellsPerWork;
                if (work < 0)
                {
                    return page.End;
                }
            }
        }
        return old.First;
    }

    /// <summary>
    /// Finds the first row of the screen for which <see cref="MostWork"/> is enough, and gives the
    /// work left; less than 0 when it was not enough for all of them.
    /// </summary>
    private (long First, long Work) FirstOfScreen(int columns, long last)
    {
        long work = MostWork;
        var rows = screen.MainRows;
        for (var number = last; number >= rows.First; number--)
        {
            work -= WorkOf(rows[(int)(number - rows.First)], columns);
            if (work < 0)
            {
                // The last row is never the first one too many: no row needs a third of it.
                return (number + 1, work);
            }
        }
        return (rows.First, work);
    }

    /// <summary>
    /// The work of a row on the screen, about as much as the same row takes from the scrollback, but
    /// with the marks and links that have to be found again.
    /// </summary>
    private int WorkOf(Row row, int columns)
    {
        row.Compact();
        var parts = row.Pictures is { } pictures
            ? PictureRuns.Words(pictures.Parts) + row.Columns / CellsPerWork
            : 0;
        var work = parts + WorkPerRow * (2 + row.Used / columns) + row.Used / sizeof(uint);
        foreach (var cell in row.Text)
        {
            work += (cell & CellText.Cluster) != 0 ? WorkPerCluster : 0;
        }
        var styles = row.Style;
        var link = 0u;
        for (var from = 0; from < styles.Length; )
        {
            work += PackedRow.StyleWords;
            if (styles[from].Link is not 0 and var next && next != link)
            {
                link = next;
                work += WorkBudget.StoredLink + screen.Text.Link(link).Length / sizeof(uint);
            }
            from += PackedRow.RunLength(styles[from..]);
        }
        return work;
    }

    /// <summary>Reads the rows that come onto the screen.</summary>
    private Row[] Take(Scrollback scrollback, long first, TerminalSize size)
    {
        var rows = new Row[size.Rows];
        var work = 0;
        // From the last row up: if the tables are full or it takes too much work, the oldest rows
        // lose their marks and links.
        for (var line = size.Rows - 1; line >= 0; line--)
        {
            var row = rows[line] = new Row(size.Columns);
            if (first + line < scrollback.End)
            {
                var page = scrollback.PageOf(first + line);
                PackedRow.Unpack(page[first + line], row, _text, screen.Pictures);
                screen.Text.Adopt(row, _text, isPlain: work > MostWork);
                work += page.Length(first + line) + _text.Links * WorkBudget.StoredLink;
            }
        }
        rows[^1].Wrapped = false;
        return rows;
    }

    private static SavedState Limit(SavedState saved, int line, TerminalSize size) =>
        saved with
        {
            Line = Math.Clamp(line, 0, size.Rows - 1),
            Column = Math.Min(saved.Column, size.Columns - 1),
            PendingWrap = false,
        };
}
