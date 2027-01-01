namespace QPortico.Terminal.Engine;

/// <summary>The rows of one screen and the cursor saved on it.</summary>
internal sealed class Grid
{
    /// <summary>
    /// The work of one call before the rows it stores lose their marks and links. One sequence can
    /// store the whole screen; a usual one does not reach this.
    /// </summary>
    internal const int MostWork = 2_000_000;

    private readonly Row[] _rows;
    private readonly Row[] _moved;
    private readonly Scrollback? _scrollback;
    private readonly IRowText? _text;
    private long _first;

    /// <summary>Creates a screen whose rows are not kept when they scroll out.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="first">The number of the first row.</param>
    internal Grid(Row[] rows, long first = 0)
    {
        _rows = rows;
        _first = first;
        _moved = new Row[rows.Length];
    }

    /// <summary>Creates a screen that continues a scrollback.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="scrollback">Receives the rows that scroll out at the top.</param>
    /// <param name="text">The text the cells refer to.</param>
    internal Grid(Row[] rows, Scrollback scrollback, IRowText text)
        : this(rows) => (_scrollback, _text) = (scrollback, text);

    /// <summary>
    /// The number of the first row. It rises by one for each row that scrolls out at the top; the
    /// others follow it.
    /// </summary>
    internal long First => _scrollback?.End ?? _first;

    /// <summary>The number of rows.</summary>
    internal int Lines => _rows.Length;

    /// <summary>A row.</summary>
    /// <param name="line">The row, from 0 at the top.</param>
    internal Row this[int line] => _rows[line];

    /// <summary>What the program saved with DECSC on this screen.</summary>
    internal SavedState Saved { get; set; }

    /// <summary>Creates blank rows.</summary>
    /// <param name="columns">The number of columns.</param>
    /// <param name="lines">The number of rows.</param>
    internal static Row[] Blank(int columns, int lines)
    {
        var rows = new Row[lines];
        for (var line = 0; line < lines; line++)
        {
            rows[line] = new Row(columns);
        }
        return rows;
    }

    /// <summary>Blanks all rows, so that they show no picture any more.</summary>
    internal void Clear()
    {
        foreach (var row in _rows)
        {
            row.Fill(default);
        }
    }

    /// <summary>Blanks all rows and forgets the saved cursor.</summary>
    internal void Reset()
    {
        Clear();
        Saved = default;
    }

    /// <summary>
    /// Moves rows up. Blank ones appear at the bottom, and those that leave the top of the screen are
    /// kept.
    /// </summary>
    /// <param name="top">The first row that moves.</param>
    /// <param name="bottom">The last row that moves.</param>
    /// <param name="count">How far, at most the number of rows that move.</param>
    /// <param name="style">The style of the blank rows.</param>
    /// <param name="continues">True when the text of the last row goes on in the first blank one.</param>
    /// <returns>The work of storing them, see <see cref="RowPacker.Work"/>.</returns>
    internal int MoveUp(int top, int bottom, int count, CellStyle style, bool continues)
    {
        var keep = top == 0;
        if (!keep)
        {
            Detach(top);
        }
        _rows[bottom].Wrapped = continues;
        var work = 0;
        for (var line = top; line < top + count; line++)
        {
            if (keep)
            {
                work += Keep(_rows[line], isPlain: work > MostWork);
            }
            _rows[line].Fill(style);
        }
        Rotate(top, bottom + 1, count);
        return work;
    }

    /// <summary>Moves rows down. Blank ones appear at the top.</summary>
    /// <param name="top">The first row that moves.</param>
    /// <param name="bottom">The last row that moves.</param>
    /// <param name="count">How far, at most the number of rows that move.</param>
    /// <param name="style">The style of the blank rows.</param>
    internal void MoveDown(int top, int bottom, int count, CellStyle style)
    {
        Detach(top);
        for (var line = bottom - count + 1; line <= bottom; line++)
        {
            _rows[line].Fill(style);
        }
        Rotate(top, bottom + 1, bottom + 1 - top - count);
        _rows[bottom].Wrapped = false;
    }

    /// <summary>Ends the wrapped text of the row above, which can be in the scrollback, because the row after
    /// it changes.</summary>
    /// <param name="line">The row that changes.</param>
    internal void Detach(int line)
    {
        if (line > 0)
        {
            _rows[line - 1].Wrapped = false;
        }
        else
        {
            _scrollback?.Detach();
        }
    }

    private int Keep(Row row, bool isPlain)
    {
        if (_scrollback == null)
        {
            _first++;
            return 0;
        }
        return _scrollback.Keep(row, _text!, isPlain);
    }

    /// <summary>Moves the first rows of a range behind the others.</summary>
    private void Rotate(int from, int to, int count)
    {
        var rows = _rows.AsSpan(from..to);
        rows[..count].CopyTo(_moved);
        rows[count..].CopyTo(rows);
        _moved.AsSpan(0, count).CopyTo(rows[^count..]);
    }
}
