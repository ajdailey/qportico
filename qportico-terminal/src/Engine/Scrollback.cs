namespace QPortico.Terminal.Engine;

/// <summary>
/// The rows that left the main screen at the top, packed. Each has a number that rises by one per
/// row and is never used again for another row of the scrollback. The oldest rows go first when
/// there are too many or when the pages are used up.
/// </summary>
/// <param name="mostRows">The most rows.</param>
/// <param name="pool">Where the pages come from.</param>
/// <param name="first">The number of the first row.</param>
internal sealed class Scrollback(int mostRows, PagePool pool, long first = 0)
{
    private readonly RowPacker _packer = new();

    /// <summary>The pages, oldest first; each has at least one row in range.</summary>
    private readonly List<Page> _pages = [];

    /// <summary>The number of the oldest row; <see cref="End"/> when there is none.</summary>
    internal long First { get; private set; } = first;

    /// <summary>The number the next row gets, which is that of the first row on the screen.</summary>
    internal long End { get; private set; } = first;

    /// <summary>
    /// <see cref="End"/> when the rows were last cleared. A view of an older row has ended.
    /// </summary>
    internal long ClearedAt { get; private set; }

    /// <summary>The most rows.</summary>
    internal int MostRows => mostRows;

    /// <summary>The pages, for a scrollback that replaces this one.</summary>
    internal PagePool Pool => pool;

    /// <summary>Finds the page of a row.</summary>
    /// <param name="number">Its number, from <see cref="First"/> to below <see cref="End"/>.</param>
    internal Page PageOf(long number)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(number, First);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(number, End);
        var (low, high) = (0, _pages.Count - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            (low, high) = _pages[middle].First <= number ? (middle, high) : (low, middle - 1);
        }
        return _pages[low];
    }

    /// <summary>
    /// The first of the newest rows that all have a width; <see cref="End"/> when there is none.
    /// </summary>
    /// <param name="columns">The width.</param>
    internal long FirstOf(int columns)
    {
        var at = _pages.Count;
        while (at > 0 && _pages[at - 1].Columns == columns)
        {
            at--;
        }
        return at == _pages.Count ? End : Math.Max(First, _pages[at].First);
    }

    /// <summary>
    /// Moves the oldest rows of another scrollback here, before any row was stored. They keep their
    /// width and get new numbers.
    /// </summary>
    /// <param name="old">The other scrollback, which uses the same pool.</param>
    /// <param name="end">The first row that stays there; it must be the first one of a page.</param>
    internal void TakeOldest(Scrollback old, long end)
    {
        var distance = First - old.First;
        while (old._pages.Count > 0 && old._pages[0].End <= end)
        {
            var page = old._pages[0];
            old._pages.RemoveAt(0);
            page.Renumber(distance);
            _pages.Add(page);
            (old.First, End) = (page.End - distance, page.End);
        }
    }

    /// <summary>Stores a row that leaves the screen.</summary>
    /// <param name="row">The row. Its cells are copied.</param>
    /// <param name="text">The text its cells refer to.</param>
    /// <param name="isPlain">True to leave out marks and links.</param>
    /// <returns>The work, see <see cref="RowPacker.Work"/>.</returns>
    internal int Keep(Row row, IRowText text, bool isPlain)
    {
        if (mostRows == 0)
        {
            First = ++End;
            return 0;
        }
        var work = Append(row, text, isPlain);
        Trim();
        return work;
    }

    /// <summary>
    /// Stores a row in the same way, but beyond <see cref="MostRows"/>. The caller goes on with
    /// <see cref="Trim"/>.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="text">The text its cells refer to.</param>
    /// <param name="isPlain">True to leave out marks and links.</param>
    /// <returns>The work, see <see cref="RowPacker.Work"/>.</returns>
    internal int Append(Row row, IRowText text, bool isPlain = false)
    {
        var packed = _packer.Pack(row, text, isPlain);
        if (row.Pictures != null)
        {
            // Before a page is dropped for it, which can hold the same picture.
            pool.Pictures?.UseRuns(PackedRow.PictureArea(packed), 1);
        }
        if (_pages.Count == 0 || _pages[^1].Columns != row.Columns || !_pages[^1].TryAdd(packed))
        {
            AddPage(row.Columns).TryAdd(packed);
        }
        End++;
        return _packer.Work;
    }

    /// <summary>Removes the oldest rows beyond <see cref="MostRows"/>.</summary>
    internal void Trim()
    {
        if (End - First > mostRows)
        {
            DropBefore(End - mostRows);
        }
    }

    /// <summary>Removes the oldest rows and gives up their pages.</summary>
    /// <param name="number">The first row that stays; <see cref="End"/> or less.</param>
    internal void DropBefore(long number)
    {
        number = Math.Max(First, number);
        Forget(First, number);
        First = number;
        while (_pages.Count > 0 && _pages[0].End <= First)
        {
            pool.Return(_pages[0]);
            _pages.RemoveAt(0);
        }
    }

    /// <summary>Removes the newest rows, whose numbers the screen takes over.</summary>
    /// <param name="end">The first row removed; <see cref="First"/> or more.</param>
    internal void Truncate(long end)
    {
        Forget(end, End);
        End = end;
        while (_pages.Count > 0 && _pages[^1].First >= end)
        {
            pool.Return(_pages[^1]);
            _pages.RemoveAt(_pages.Count - 1);
        }
        if (_pages.Count > 0 && _pages[^1].End > end)
        {
            _pages[^1].Truncate(end);
        }
    }

    /// <summary>Removes all rows.</summary>
    internal void Clear()
    {
        pool.Pictures?.ForgetRuns();
        DropBefore(End);
        ClearedAt = End;
    }

    /// <summary>
    /// Ends the text of the newest row, because the first row on the screen changes.
    /// </summary>
    internal void Detach()
    {
        if (End > First)
        {
            _pages[^1][End - 1][0] &= ~(PackedRow.Wrapped | PackedRow.Gap);
        }
    }

    /// <summary>
    /// Removes the oldest pages while they and the pictures need more than the limit. The last one
    /// stays.
    /// </summary>
    internal void MakeRoom()
    {
        if (!pool.IsOver)
        {
            return;
        }
        pool.DropSpare();
        while (pool.IsOver && _pages.Count > 1)
        {
            DropBefore(_pages[0].End);
        }
    }

    /// <summary>Tells the store that rows are gone, and with them parts of pictures.</summary>
    /// <param name="from">The first row.</param>
    /// <param name="to">The row after the last one.</param>
    private void Forget(long from, long to)
    {
        while (from < to && pool.Pictures is { HasRuns: true } pictures)
        {
            var page = PageOf(from);
            for (var end = Math.Min(to, page.End); from < end; from++)
            {
                if (PackedRow.PictureArea(page[from]) is { IsEmpty: false } area)
                {
                    pictures.UseRuns(area, -1);
                }
            }
        }
    }

    private Page AddPage(int columns)
    {
        var page = pool.Rent(_pages.Count > 0);
        if (page == null)
        {
            page = _pages[0];
            Forget(First, page.End);
            _pages.RemoveAt(0);
            First = Math.Max(First, page.End);
        }
        page.Reset(End, columns);
        _pages.Add(page);
        return page;
    }
}
