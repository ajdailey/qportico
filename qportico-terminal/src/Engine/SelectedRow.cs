using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The selected text of one row as the screen shows it, hidden characters as blanks. It is used
/// again for the next row.
/// </summary>
internal sealed class SelectedRow
{
    private char[] _chars = new char[256];
    private int _length;

    /// <summary>
    /// The text, valid until the next row. Without <see cref="GoesOn"/> the blanks at its end are
    /// left out.
    /// </summary>
    internal ReadOnlySpan<char> Text => _chars.AsSpan(0, _length);

    /// <summary>True when the next selected row belongs to the same line.</summary>
    internal bool GoesOn { get; private set; }

    /// <summary>Reads the text.</summary>
    /// <param name="row">The row.</param>
    /// <param name="span">The selected columns, both included.</param>
    /// <param name="goesOn">True when the next row belongs to the same line.</param>
    internal void Read(ShownRow row, (int From, int To) span, bool goesOn)
    {
        GoesOn = goesOn;
        _length = 0;
        var end = goesOn ? row.Length : Math.Min(row.Length, row.TextEnd);
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        for (var column = span.From; column <= Math.Min(span.To, end - 1); column++)
        {
            var cell = row.TextAt(column);
            if ((cell & CellText.Second) != 0)
            {
                continue;
            }
            if (_chars.Length - _length < 2 * scalars.Length)
            {
                Array.Resize(ref _chars, 2 * _chars.Length);
            }
            if (row.IsBlank(column))
            {
                var width = (cell & CellText.Wide) != 0 ? 2 : 1;
                _chars.AsSpan(_length, width).Fill(' ');
                _length += width;
                continue;
            }
            foreach (var scalar in scalars[..row.Text.Read(cell, scalars)])
            {
                _length += new Rune(scalar).EncodeToUtf16(_chars.AsSpan(_length));
            }
        }
        if (!goesOn)
        {
            _length = Text.TrimEnd(' ').Length;
        }
    }
}
