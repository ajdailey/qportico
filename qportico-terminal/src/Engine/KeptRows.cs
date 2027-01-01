namespace QPortico.Terminal.Engine;

/// <summary>The copied text of one row.</summary>
/// <param name="Text">The text, without the blanks at the end of a line.</param>
/// <param name="GoesOn">True when the next row belongs to the same line.</param>
internal readonly record struct KeptRow(string Text, bool GoesOn)
{
    /// <summary>Leaves the text out, which is private.</summary>
    public override string ToString() => nameof(KeptRow);
}

/// <summary>
/// The selected text of consecutive rows as it was before output could change them. Rows that showed
/// on the screen stay here when they scroll away: a part of the text could be another command. The
/// others leave with the scrollback.
/// </summary>
/// <param name="live">The number of the first row on the screen.</param>
internal sealed class KeptRows(long live)
{
    private readonly List<KeptRow> _rows = [];
    private long _live = live;

    /// <summary>The number of the first row.</summary>
    internal long First { get; private set; }

    /// <summary>The number of characters.</summary>
    internal int Length => _rows.Sum(row => row.Text.Length);

    /// <summary>The rows, oldest first.</summary>
    internal IReadOnlyList<KeptRow> Rows => _rows;

    /// <summary>Adds the rows before those there are.</summary>
    /// <param name="first">The number of the first one.</param>
    /// <param name="rows">The rows.</param>
    internal void AddBefore(long first, List<KeptRow> rows)
    {
        First = first;
        _rows.InsertRange(0, rows);
    }

    /// <summary>Notes which rows show on the screen, also after a new height.</summary>
    /// <param name="live">The number of the first one.</param>
    internal void Show(long live) => _live = Math.Min(_live, live);

    /// <summary>Drops the rows that left the scrollback and never showed on the screen since.</summary>
    /// <param name="first">The number of the oldest row there is.</param>
    internal void DropBefore(long first)
    {
        var count = (int)Math.Clamp(Math.Min(first, _live) - First, 0, _rows.Count);
        _rows.RemoveRange(0, count);
        First += count;
    }
}
