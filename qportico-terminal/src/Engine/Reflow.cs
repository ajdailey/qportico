namespace QPortico.Terminal.Engine;

/// <summary>
/// Wraps rows again for another width. It takes them one after the other and stores the new ones at
/// once, so a text that wrapped over the whole scrollback needs no more memory than a short one.
/// Pictures are not wrapped: what is past the new width is lost, and so are the parts beside the second
/// and later rows of a line.
/// </summary>
/// <param name="target">Receives the new rows.</param>
/// <param name="columns">The new width.</param>
internal sealed class Reflow(Scrollback target, int columns)
{
    private readonly Row _row = new(columns);
    private readonly RowText _text = new();
    private readonly LinkMap _links = new();

    /// <summary>
    /// The most words of links written. Each new row needs its own copy, so a wide screen full of
    /// long links would otherwise take gigabytes to wrap at a small width.
    /// </summary>
    internal const int MostLinkWords = 2 * Resizer.MostWork;

    private int _linkWords;

    /// <summary>True while the row before ended with a wrap.</summary>
    private bool _continues;

    /// <summary>Adds a row.</summary>
    /// <param name="view">The row in the old width.</param>
    /// <param name="number">Its old number.</param>
    /// <param name="places">
    /// Places in the old rows. Those in this row become places in the new ones.
    /// </param>
    internal void Add(RowView view, long number, Span<Place> places)
    {
        var row = view.Cells;
        row.Compact();
        // A row that goes on has all its cells, blank ones included, but not the free one.
        var length = row.Wrapped ? row.Columns - (row.HasGap ? 1 : 0) : row.Used;
        if (length > 0 && _row.Used == columns)
        {
            Flush(wrapped: true);
        }
        if (!_continues)
        {
            // In further rows of a line, the parts would land in other columns.
            _row.TakePictures(row, null);
        }
        _row.IsPrompt |= row.IsPrompt;
        for (var from = 0; from < length; )
        {
            from += AddPart(view, from, length, number, places);
        }
        foreach (ref var place in places)
        {
            if (!place.IsFound && place.Old.Row == number && place.Old.Column >= length)
            {
                place = row.Wrapped
                    ? place with
                    {
                        Old = new TextPosition(number + 1, 0),
                    }
                    : Found(place, After(place.Old.Column - length));
            }
        }
        _continues = row.Wrapped;
        if (!_continues)
        {
            _row.FillRest(row.FillStyle);
            Flush(wrapped: false);
        }
    }

    /// <summary>Ends the text. Call it after the last row.</summary>
    internal void End()
    {
        if (_continues)
        {
            Flush(wrapped: false);
        }
    }

    /// <summary>
    /// Adds the cells that fit the new row and gives their number. It is 0 when a wide character
    /// starts the next row.
    /// </summary>
    private int AddPart(RowView view, int from, int length, long number, Span<Place> places)
    {
        if (_row.Used == columns)
        {
            Flush(wrapped: true);
        }
        var row = view.Cells;
        var count = Math.Min(length - from, columns - _row.Used);
        var isCut = from + count < row.Columns && (row.TextAt(from + count) & CellText.Second) != 0;
        if (isCut)
        {
            count--;
        }
        // A wide character has no place in a screen of one column.
        var skipped = isCut && columns == 1 ? 2 : 0;
        foreach (ref var place in places)
        {
            var column = place.Old.Column - from;
            if (
                !place.IsFound
                && place.Old.Row == number
                && column >= 0
                && column < Math.Max(count, skipped)
            )
            {
                place = Found(
                    place,
                    new TextPosition(target.End, _row.Used + (skipped == 0 ? column : 0))
                );
            }
        }
        if (skipped > 0)
        {
            return skipped;
        }
        Copy(view, from, count);
        if (isCut)
        {
            _row.HasGap = true;
            Flush(wrapped: true);
        }
        return count;
    }

    private void Copy(RowView view, int from, int count)
    {
        var start = _row.Used;
        _row.Append(view.Cells, from, count);
        if (view.Unpacked is not { HasMarks: false })
        {
            foreach (ref var cell in _row.Text[start..])
            {
                if ((cell & CellText.Cluster) != 0)
                {
                    cell = _text.AddMarks(cell, view.Text);
                }
            }
        }
        if (view.Unpacked is { Links: 0 } || !_row.IsStyled)
        {
            return;
        }
        // The map ends with either row, and this part belongs to one old and one new row.
        _links.Clear();
        var isFull = _linkWords > MostLinkWords;
        foreach (ref var style in _row.Style[start..])
        {
            style = style with { Link = isFull ? 0 : _links.Number(style.Link, view.Text, _text) };
        }
    }

    /// <summary>
    /// The place a number of columns after the text of the current row. Only directly after a full
    /// row it is past the last column.
    /// </summary>
    private TextPosition After(int distance) =>
        new(target.End, distance == 0 ? _row.Used : Math.Min(_row.Used + distance, columns - 1));

    private static Place Found(Place place, TextPosition position) => place with { New = position };

    private void Flush(bool wrapped)
    {
        _row.Wrapped = wrapped;
        target.Append(_row, _text);
        _linkWords += _text.LinkArea.Length;
        _row.Fill(default);
        _text.Clear();
    }

    /// <summary>A place whose text is followed into the new rows.</summary>
    /// <param name="Old">The place in the old rows.</param>
    /// <param name="New">The place in the new rows, or null while its row was not added.</param>
    internal readonly record struct Place(TextPosition Old, TextPosition? New = null)
    {
        /// <summary>True when the text was found.</summary>
        internal bool IsFound => New != null;
    }
}
