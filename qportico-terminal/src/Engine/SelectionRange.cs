using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The selected text. Its ends are row numbers, so it stays on its text while output scrolls, and
/// it shrinks when the scrollback drops its rows. Another screen or width ends it.
/// <para>
/// A copy gives the text as it was when the user selected it. Rows of the scrollback do not change;
/// the text of those on the screen is kept before the next output.
/// </para>
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="words">The characters of a word.</param>
/// <param name="mostKept">The most characters kept.</param>
internal sealed class SelectionRange(
    Screen screen,
    WordRules words,
    int mostKept = SelectionRange.MostKept
)
{
    /// <summary>
    /// The most characters kept, 8 MB. Only a screen of over 100,000 cells full of marks has more.
    /// The selection then ends, because a part of the text could be another command.
    /// </summary>
    internal const int MostKept = 4_000_000;

    private readonly ShownRow _row = new(screen);
    private readonly SelectedRow _text = new();
    private SelectionUnit _unit;

    /// <summary>What the selection started with.</summary>
    private Ends? _anchor;

    /// <summary>
    /// The first and the last cell; for a rectangle, two opposite corners of it, the first one at
    /// the top left.
    /// </summary>
    private Ends? _range;

    /// <summary>Where the user moved the end last.</summary>
    private TextPosition? _head;

    /// <summary>The text of the rows that output can have changed since, or null.</summary>
    private KeptRows? _kept;

    /// <summary>Null when it has to be found out again.</summary>
    private bool? _isChanged;
    private int _switches;

    /// <summary>The characters of a word.</summary>
    internal WordRules Words { get; set; } = words;

    /// <summary>True when text is selected.</summary>
    internal bool Exists => _range != null;

    /// <summary>
    /// True when a copy gives other text than the selected cells show, because output changed them.
    /// </summary>
    internal bool IsChanged => _isChanged ??= FindChange();

    private bool IsRectangle => _unit == SelectionUnit.Rectangle;

    /// <summary>
    /// Starts a selection. By character it is empty until extended, so a click selects nothing.
    /// </summary>
    /// <param name="at">A cell of an existing row.</param>
    /// <param name="unit">What it grows by.</param>
    internal void Start(TextPosition at, SelectionUnit unit)
    {
        Clear();
        _unit = unit;
        _switches = screen.Switches;
        _anchor = Around(at);
        _range = unit is SelectionUnit.Word or SelectionUnit.Line ? _anchor : null;
    }

    /// <summary>
    /// Moves the end and takes the text that shows now. Does nothing without a start or where the end
    /// already is: the release of the button would otherwise take what output put there meanwhile.
    /// </summary>
    /// <param name="to">A cell of an existing row.</param>
    internal void Extend(TextPosition to)
    {
        if (_anchor is not (var start, var end) || to == _head)
        {
            return;
        }
        (_head, _kept, _isChanged) = (to, null, null);
        if (IsRectangle)
        {
            _range = new Ends(
                new(Math.Min(start.Row, to.Row), Math.Min(start.Column, to.Column)),
                new(Math.Max(start.Row, to.Row), Math.Max(start.Column, to.Column))
            );
            return;
        }
        var head = Around(to);
        _range = new Ends(head.Start < start ? head.Start : start, head.End > end ? head.End : end);
    }

    /// <summary>Selects from the oldest row to the last one with text.</summary>
    internal void All()
    {
        Clear();
        _unit = SelectionUnit.Character;
        _switches = screen.Switches;
        for (var number = _row.Rows.End - 1; number >= _row.Rows.First; number--)
        {
            _row.Read(number);
            if (HasText())
            {
                _range = new Ends(
                    new TextPosition(_row.Rows.First, 0),
                    new TextPosition(number, screen.Columns - 1)
                );
                return;
            }
        }
    }

    /// <summary>Removes the selection.</summary>
    internal void Clear()
    {
        (_anchor, _range, _head) = (null, null, null);
        (_kept, _isChanged) = (null, null);
    }

    /// <summary>
    /// Keeps the text that a change of the screen could alter. Call it before each. Rows that come
    /// back from the scrollback are kept before the next one.
    /// </summary>
    /// <returns>The cells read, for the work budget.</returns>
    internal int BeforeOutput()
    {
        if (_range is not (var start, var end))
        {
            return 0;
        }
        var live = _row.Rows.Live;
        _kept?.Show(live);
        // The newest row of the scrollback can lose its connection to the first one of the screen.
        var first = Math.Max(start.Row, live - 1);
        var last = _kept is { } kept ? kept.First - 1 : end.Row;
        if (first > last)
        {
            return 0;
        }
        _kept ??= new KeptRows(live);
        var (rows, length) = (new List<KeptRow>(), _kept.Length);
        for (var number = first; number <= last; number++)
        {
            Read(number);
            rows.Add(new KeptRow(_text.Text.ToString(), _text.GoesOn));
            length += _text.Text.Length;
            if (length > mostKept)
            {
                Clear();
                break;
            }
        }
        _kept?.AddBefore(first, rows);
        return rows.Count * screen.Columns;
    }

    /// <summary>
    /// Adapts to what output or a new size changed. Call it after each, before any other member.
    /// </summary>
    internal void Follow()
    {
        _isChanged = null;
        if (_switches != screen.Switches)
        {
            Clear();
        }
        _anchor = Trim(_anchor);
        _range = Trim(_range);
        _kept?.DropBefore(_row.Rows.First);
    }

    /// <summary>
    /// Gives the selected columns of a row, both included; empty when To is less. A wide character is
    /// selected whole.
    /// </summary>
    /// <param name="row">The row.</param>
    internal (int From, int To) Span(ShownRow row)
    {
        if (_range is not (var start, var end) || row.Number < start.Row || row.Number > end.Row)
        {
            return (0, -1);
        }
        var from = IsRectangle || row.Number == start.Row ? start.Column : 0;
        var to = IsRectangle || row.Number == end.Row ? end.Column : row.Columns - 1;
        return (
            (row.TextAt(from) & CellText.Second) != 0 ? from - 1 : from,
            (row.TextAt(to) & CellText.Wide) != 0 ? to + 1 : to
        );
    }

    /// <summary>
    /// The selected text as the screen showed it when it was selected, hidden characters as blanks.
    /// Rows of one wrapped line are joined, except in a rectangle.
    /// </summary>
    /// <param name="cancel">Ends the work, which grows with the length.</param>
    /// <exception cref="OperationCanceledException">It was canceled.</exception>
    internal string Text(CancellationToken cancel)
    {
        if (_range is not (var start, var end))
        {
            return "";
        }
        var text = new CopiedText();
        var last = _kept is { } kept ? kept.First - 1 : end.Row;
        for (var number = start.Row; number <= last; number++)
        {
            cancel.ThrowIfCancellationRequested();
            Read(number);
            text.Append(_text.Text);
            if (!_text.GoesOn)
            {
                text.EndLine(number == end.Row);
            }
        }
        for (var at = 0; at < _kept?.Rows.Count; at++)
        {
            var row = _kept.Rows[at];
            text.Append(row.Text);
            if (!row.GoesOn)
            {
                text.EndLine(at == _kept.Rows.Count - 1);
            }
        }
        return text.ToString();
    }

    /// <summary>Reads the text that a selected row shows.</summary>
    private void Read(long number)
    {
        _row.Read(number);
        _text.Read(
            _row,
            Span(_row),
            goesOn: _row.Continues && !IsRectangle && number < _range!.Value.End.Row
        );
    }

    private bool FindChange()
    {
        if (_range is not (var start, var end) || _kept is not { } kept)
        {
            return false;
        }
        for (var at = 0; at < kept.Rows.Count; at++)
        {
            var number = kept.First + at;
            if (number < start.Row || number > end.Row)
            {
                return true;
            }
            Read(number);
            var (text, goesOn) = kept.Rows[at];
            if (goesOn != _text.GoesOn || !_text.Text.SequenceEqual(text))
            {
                return true;
            }
        }
        return false;
    }

    private bool HasText()
    {
        for (var column = 0; column < _row.TextEnd; column++)
        {
            if (!_row.IsBlank(column))
            {
                return true;
            }
        }
        return false;
    }

    private Ends? Trim(Ends? range)
    {
        var (first, last) = (_row.Rows.First, _row.Rows.End - 1);
        if (range is not (var start, var end) || end.Row < first || start.Row > last)
        {
            return null;
        }
        if (start.Row < first)
        {
            start = new TextPosition(first, IsRectangle ? start.Column : 0);
        }
        if (end.Row > last)
        {
            end = new TextPosition(last, IsRectangle ? end.Column : screen.Columns - 1);
        }
        return new Ends(start, end);
    }

    private Ends Around(TextPosition at)
    {
        switch (_unit)
        {
            case SelectionUnit.Word:
                var (start, end) = new WordFinder(_row, Words).Around(at);
                return new Ends(start, end);
            case SelectionUnit.Line:
                var (first, last) = (at.Row, at.Row);
                while (_row.Rows.Continues(first - 1))
                {
                    first--;
                }
                while (_row.Rows.Continues(last))
                {
                    last++;
                }
                return new Ends(new(first, 0), new(last, screen.Columns - 1));
            default:
                return new Ends(at, at);
        }
    }

    private readonly record struct Ends(TextPosition Start, TextPosition End);
}
