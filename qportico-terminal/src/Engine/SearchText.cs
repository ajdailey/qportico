using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The text of a part of a line and the cell of each character: as a copy of the line would give it,
/// but without the characters that show nothing, which could split a word. A cut part has the row before it, for the edge of a word, and enough of the line after
/// it to hold any text that starts in the part.
/// </summary>
/// <param name="screen">The screen.</param>
internal sealed class SearchText(Screen screen)
{
    /// <summary>
    /// The cells after a part: two for each character of the longest text, and the one that tells
    /// whether a word goes on.
    /// </summary>
    internal const int CellsAfter = 2 * Core.Terminal.TerminalSearch.MostText + 2;

    private readonly ShownRow _row = new(screen);
    private char[] _chars = new char[256];
    private int[] _cells = new int[256];
    private int _length;

    /// <summary>The places of the hidden wide characters: two blanks in one cell.</summary>
    private int _hidden;
    private long _firstRow;
    private LinePart _part;

    /// <summary>The characters. They are valid until the next call of <see cref="Read"/>.</summary>
    internal ReadOnlySpan<char> Text => _chars.AsSpan(0, _length);

    /// <summary>True when no character is in the part itself.</summary>
    internal bool IsEmpty => Start == End;

    private int Start { get; set; }

    private int End { get; set; }

    /// <summary>Reads a part.</summary>
    /// <param name="part">The part, which must exist.</param>
    internal void Read(LinePart part)
    {
        _part = part;
        _length = Start = _hidden = 0;
        _firstRow = part.IsCut ? part.First - 1 : part.First;
        for (var number = _firstRow; number < part.End; number++)
        {
            if (number == part.First)
            {
                Start = _length;
            }
            Append(number);
        }
        End = _length;
        var cells = 0;
        for (var number = part.End; _row.Continues && cells < CellsAfter; number++)
        {
            Append(number);
            cells += _row.Length;
        }
        if (!_row.Continues)
        {
            _length = Text.TrimEnd(' ').Length;
            (Start, End) = (Math.Min(Start, _length), Math.Min(End, _length));
        }
    }

    /// <summary>Copies what was read.</summary>
    internal PartText Copy() =>
        new(_part, _firstRow, _chars[.._length], _cells[.._length], Start, End, Hash);

    /// <summary>A number that is the same for the same text in as many cells.</summary>
    internal int Hash => HashCode.Combine(string.GetHashCode(Text), Start, End, _hidden);

    /// <summary>
    /// Tells whether a copy has the same matches: the same characters, in as many cells. Its rows can
    /// be others.
    /// </summary>
    /// <param name="copy">The copy.</param>
    internal bool IsLike(PartText copy)
    {
        if ((Start, End) != (copy.Start, copy.End) || !Text.SequenceEqual(copy.Text))
        {
            return false;
        }
        var cells = copy.Cells;
        for (var at = 1; at < _length; at++)
        {
            if (_cells[at] == _cells[at - 1] != (cells[at] == cells[at - 1]))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The cell of a character; for a wide one, its first cell.</summary>
    /// <param name="at">The character.</param>
    internal TextPosition PositionOf(int at) => PartText.PositionOf(_firstRow, _cells[at]);

    private void Append(long number)
    {
        _row.Read(number);
        var columns = _row.Continues ? _row.Length : _row.TextEnd;
        var place = (int)(number - _firstRow) * PartText.RowStep;
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        ReadOnlySpan<uint> stored = _row.Cells.Text;
        ReadOnlySpan<CellStyle> styles = _row.Cells.Style;
        MakeRoom(columns);
        for (var column = 0; column < columns; column++)
        {
            // Most text is ASCII that shows; the rest of the loop takes several times as long.
            if (
                _length < _chars.Length
                && column < stored.Length
                && (stored[column] & ~0x7Fu) == CellText.NarrowText
                && (styles.IsEmpty || (styles[column].Attributes & CellAttributes.Hidden) == 0)
            )
            {
                Add((char)(stored[column] & 0x7F), place + column);
                continue;
            }
            var cell = _row.TextAt(column);
            if ((cell & CellText.Second) != 0)
            {
                continue;
            }
            MakeRoom(2 * scalars.Length);
            if (_row.IsBlank(column))
            {
                // A copy has two blanks for a hidden wide character.
                Add(' ', place + column);
                if ((cell & CellText.Wide) != 0)
                {
                    Add(' ', place + column);
                    _hidden = HashCode.Combine(_hidden, _length);
                }
                continue;
            }
            foreach (var scalar in scalars[.._row.Text.Read(cell, scalars)])
            {
                if (IgnorableTable.Contains(scalar))
                {
                    continue;
                }
                var length = new Rune(scalar).EncodeToUtf16(_chars.AsSpan(_length));
                _cells.AsSpan(_length, length).Fill(place + column);
                _length += length;
            }
        }
    }

    private void Add(char character, int cell)
    {
        _chars[_length] = character;
        _cells[_length++] = cell;
    }

    private void MakeRoom(int count)
    {
        if (_length + count > _chars.Length)
        {
            var size = Math.Max(_chars.Length * 2, _length + count);
            Array.Resize(ref _chars, size);
            Array.Resize(ref _cells, size);
        }
    }
}
