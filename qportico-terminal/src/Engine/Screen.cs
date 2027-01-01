using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The state that printing and control sequences change: the rows of both screens, the cursor, the
/// margins and the tab stops. Both screens share all but their rows and their saved cursor. Rows
/// and columns count from 0. This class moves the cursor; <see cref="Printer"/>,
/// <see cref="Eraser"/> and <see cref="Scroller"/> change rows.
/// </summary>
internal sealed class Screen
{
    /// <summary>Creates a blank screen.</summary>
    /// <param name="size">The size.</param>
    /// <param name="scrollback">The rows to keep above the main screen.</param>
    /// <param name="links">The links of the cells, if the owner has any.</param>
    internal Screen(TerminalSize size, Scrollback scrollback, ILinkTable? links = null)
    {
        (Columns, Lines) = (size.Columns, size.Rows);
        Scrollback = scrollback;
        Links = links;
        Text = new ScreenText(Clusters, links);
        Rows = MainRows = new Grid(Grid.Blank(Columns, Lines), scrollback, Text);
        Margins = Full;
    }

    /// <summary>The number of columns.</summary>
    internal int Columns { get; private set; }

    /// <summary>The number of rows.</summary>
    internal int Lines { get; private set; }

    /// <summary>The rows above the main screen.</summary>
    internal Scrollback Scrollback { get; private set; }

    /// <summary>The characters with combining marks.</summary>
    internal Clusters Clusters { get; } = new();

    /// <summary>The links of the cells, or null.</summary>
    internal ILinkTable? Links { get; }

    /// <summary>The pictures of the cells and of the scrollback, or null.</summary>
    internal PictureStore? Pictures => Scrollback.Pool.Pictures;

    /// <summary>What the cells of both screens refer to.</summary>
    internal ScreenText Text { get; }

    /// <summary>The rows of the screen that shows.</summary>
    internal Grid Rows { get; private set; }

    /// <summary>The rows of the main screen.</summary>
    internal Grid MainRows { get; private set; }

    /// <summary>The rows of the alternate screen, or null before its first use.</summary>
    internal Grid? AlternateRows { get; private set; }

    /// <summary>True while the alternate screen shows.</summary>
    internal bool IsAlternate => Rows != MainRows;

    /// <summary>How often the program changed between the screens, a full reset included.</summary>
    internal int Switches { get; private set; }

    /// <summary>The row of the cursor.</summary>
    internal Row Row => Rows[Line];

    /// <summary>The cursor's row.</summary>
    internal int Line { get; private set; }

    /// <summary>The cursor's column; the last one while a wrap is pending.</summary>
    internal int Column { get; private set; }

    /// <summary>
    /// True after a character in the last column: the next one goes to the next row, if
    /// <see cref="Wrap"/> is on.
    /// </summary>
    internal bool PendingWrap { get; set; }

    /// <summary>The style of new text. Its background also fills erased cells.</summary>
    internal CellStyle Style { get; set; }

    /// <summary>The character sets.</summary>
    internal Charsets Charsets { get; set; }

    /// <summary>The set the next character alone uses, or null.</summary>
    internal int? SingleShift { get; set; }

    /// <summary>The part that scrolls.</summary>
    internal Margins Margins { get; private set; }

    /// <summary>The tab stops.</summary>
    internal TabStops Tabs { get; } = new();

    /// <summary>Mode 4: new text moves the rest of the row to the right.</summary>
    internal bool Insert { get; set; }

    /// <summary>Mode 7: text past the last column goes to the next row.</summary>
    internal bool Wrap { get; set; } = true;

    /// <summary>
    /// Mode 6: positions count from the margins and stay inside them. Change it with
    /// <see cref="SetOrigin"/>.
    /// </summary>
    internal bool Origin { get; private set; }

    /// <summary>Mode 69: left and right margins can be set.</summary>
    internal bool HasSideMargins { get; private set; }

    /// <summary>True when the margins reach the first and the last column.</summary>
    internal bool HasFullWidth => Margins.Width == Columns;

    /// <summary>True when the cursor is inside the margins.</summary>
    internal bool IsInMargins => Margins.HasLine(Line) && Margins.HasColumn(Column);

    /// <summary>The last column text at the cursor can use.</summary>
    internal int LastTextColumn => Column <= Margins.Right ? Margins.Right : Columns - 1;

    private Margins Full => new(0, Lines - 1, 0, Columns - 1);

    /// <summary>
    /// Shows the main or the alternate screen. The cursor stays where it is. A change ends the
    /// current link, so that a program does not write into the link of another one.
    /// </summary>
    /// <param name="alternate">True for the alternate screen.</param>
    internal void Show(bool alternate)
    {
        if (alternate != IsAlternate)
        {
            Rows = alternate ? AlternateRows ??= new Grid(Grid.Blank(Columns, Lines)) : MainRows;
            EndLink();
            Switches++;
        }
    }

    /// <summary>Ends the current link: text printed from here on belongs to none.</summary>
    internal void EndLink() => Style = Style with { Link = 0 };

    /// <summary>
    /// Puts all of this class, the text and the scrollback included, into the state after creation.
    /// </summary>
    internal void Reset()
    {
        Switches++;
        AlternateRows?.Reset();
        Rows = MainRows;
        SoftReset();
        MainRows.Reset();
        Scrollback.Clear();
        Pictures?.Restart();
        Tabs.Reset();
        MoveTo(0, 0);
        SingleShift = null;
    }

    /// <summary>
    /// As <see cref="Reset"/>, but the main screen shows with its text, the scrollback and the cursor the
    /// program saved there. Without one, or on the main screen, the cursor stays.
    /// </summary>
    internal void ResetState()
    {
        if (IsAlternate)
        {
            Show(false);
            if (MainRows.Saved.IsSet)
            {
                Restore();
            }
        }
        AlternateRows?.Reset();
        SoftReset();
        Tabs.Reset();
        SingleShift = null;
    }

    /// <summary>
    /// Takes over the rows of another size. The margins are removed; origin mode and the tab stops
    /// stay.
    /// </summary>
    /// <param name="size">The size.</param>
    /// <param name="scrollback">The rows above the main screen.</param>
    /// <param name="main">The main screen.</param>
    /// <param name="alternate">The alternate screen, if it was used.</param>
    /// <param name="cursor">The cursor on the screen that shows.</param>
    internal void Resize(
        TerminalSize size,
        Scrollback scrollback,
        Grid main,
        Grid? alternate,
        TextPosition cursor
    )
    {
        var isAlternate = IsAlternate;
        (Columns, Lines, Scrollback) = (size.Columns, size.Rows, scrollback);
        (MainRows, AlternateRows) = (main, alternate);
        Rows = isAlternate ? alternate! : main;
        Margins = Full;
        MoveTo((int)cursor.Row, cursor.Column);
        PendingWrap = cursor.Column == size.Columns;
    }

    /// <summary>
    /// The part of DECSTR this class holds. The text, the cursor position, a pending wrap and the
    /// tab stops stay. The current link ends.
    /// </summary>
    internal void SoftReset()
    {
        Margins = Full;
        HasSideMargins = Origin = Insert = false;
        Wrap = true;
        Style = default;
        Charsets = default;
        Rows.Saved = default;
    }

    /// <summary>Saves the cursor on the screen that shows.</summary>
    internal void Save() =>
        Rows.Saved = new SavedState(Line, Column, PendingWrap, Style, Charsets, Origin, true);

    /// <summary>
    /// Restores the cursor of the screen that shows. The current link goes on. In origin mode the
    /// cursor moves into the margins, which can have changed.
    /// </summary>
    internal void Restore()
    {
        var saved = Rows.Saved;
        Style = saved.Style with { Link = Style.Link };
        Charsets = saved.Charsets;
        Origin = saved.Origin;
        MoveTo(saved.Line, saved.Column);
        PendingWrap = saved.PendingWrap && (Line, Column) == (saved.Line, saved.Column);
    }

    /// <summary>Moves the cursor and ends a pending wrap.</summary>
    /// <param name="line">The row; limited to the screen, in origin mode to the margins.</param>
    /// <param name="column">The column; limited in the same way.</param>
    internal void MoveTo(int line, int column)
    {
        var limits = Origin ? Margins : Full;
        Line = Math.Clamp(line, limits.Top, limits.Bottom);
        Column = Math.Clamp(column, limits.Left, limits.Right);
        PendingWrap = false;
    }

    /// <summary>Moves the cursor to a position as a program gives it.</summary>
    /// <param name="line">The row from 1, or null to stay.</param>
    /// <param name="column">The column from 1, or null to stay.</param>
    internal void Position(int? line, int? column)
    {
        var (top, left) = Origin ? (Margins.Top, Margins.Left) : (0, 0);
        MoveTo(line + top - 1 ?? Line, column + left - 1 ?? Column);
    }

    /// <summary>Moves up. A cursor at or below the top margin stops there.</summary>
    /// <param name="count">The rows.</param>
    internal void Up(int count) =>
        MoveTo(Math.Max(Line - count, Line >= Margins.Top ? Margins.Top : 0), Column);

    /// <summary>Moves down. A cursor at or above the bottom margin stops there.</summary>
    /// <param name="count">The rows.</param>
    internal void Down(int count) =>
        MoveTo(Math.Min(Line + count, Line <= Margins.Bottom ? Margins.Bottom : Lines - 1), Column);

    /// <summary>Moves right. A cursor at or left of the right margin stops there.</summary>
    /// <param name="count">The columns.</param>
    internal void Forward(int count) => MoveTo(Line, Math.Min(Column + count, LastTextColumn));

    /// <summary>Moves left. A cursor at or right of the left margin stops there.</summary>
    /// <param name="count">The columns.</param>
    internal void Back(int count) => MoveTo(Line, Math.Max(Column - count, FirstTextColumn));

    /// <summary>Moves to the left margin, from left of it to the first column.</summary>
    internal void Return() => MoveTo(Line, FirstTextColumn);

    /// <summary>Moves right by tab stops. A pending wrap stays.</summary>
    /// <param name="count">The number of stops.</param>
    internal void Tab(int count)
    {
        var last = LastTextColumn;
        for (; count > 0 && Column < last; count--)
        {
            Column = Tabs.Next(Column, last);
        }
    }

    /// <summary>
    /// Moves left by tab stops, to the first column or in origin mode to the left margin.
    /// </summary>
    /// <param name="count">The number of stops.</param>
    internal void TabBack(int count)
    {
        var first = Origin ? Margins.Left : 0;
        PendingWrap = false;
        for (; count > 0 && Column > first; count--)
        {
            Column = Tabs.Previous(Column, first);
        }
    }

    /// <summary>Places the cursor after printed text.</summary>
    /// <param name="column">The next column; past the last one a wrap is pending.</param>
    /// <param name="last">The last column the text could use.</param>
    internal void Advance(int column, int last)
    {
        PendingWrap = column > last;
        Column = Math.Min(column, last);
    }

    /// <summary>Changes origin mode and moves the cursor to the first position.</summary>
    /// <param name="origin">True to count from the margins.</param>
    internal void SetOrigin(bool origin)
    {
        Origin = origin;
        Position(1, 1);
    }

    /// <summary>
    /// Sets the top and bottom margins and moves the cursor to the first position. A region of
    /// less than two rows is ignored.
    /// </summary>
    /// <param name="top">The first row, from 1.</param>
    /// <param name="bottom">The last row; 0 or past the screen is the last one.</param>
    internal void SetTopBottom(int top, int bottom)
    {
        if (Region(top, bottom, Lines) is { } rows)
        {
            Margins = Margins with { Top = rows.First, Bottom = rows.Last };
            Position(1, 1);
        }
    }

    /// <summary>
    /// Sets the left and right margins, while <see cref="HasSideMargins"/>, as
    /// <see cref="SetTopBottom"/>.
    /// </summary>
    /// <param name="left">The first column, from 1.</param>
    /// <param name="right">The last column; 0 or past the screen is the last one.</param>
    internal void SetLeftRight(int left, int right)
    {
        if (HasSideMargins && Region(left, right, Columns) is { } columns)
        {
            Margins = Margins with { Left = columns.First, Right = columns.Last };
            Position(1, 1);
        }
    }

    /// <summary>Changes mode 69. The cursor stays; without the mode the margins are gone.</summary>
    /// <param name="on">True to allow left and right margins.</param>
    internal void SetSideMargins(bool on)
    {
        HasSideMargins = on;
        if (!on)
        {
            Margins = Margins with { Left = 0, Right = Columns - 1 };
        }
    }

    /// <summary>Removes the margins and origin mode, as DECALN does. Mode 69 stays.</summary>
    internal void RemoveMargins()
    {
        Margins = Full;
        Origin = false;
    }

    private int FirstTextColumn => Column >= Margins.Left ? Margins.Left : 0;

    private static (int First, int Last)? Region(int first, int last, int size)
    {
        last = last == 0 ? size : Math.Min(last, size);
        first = Math.Max(first, 1);
        return first < last ? (first - 1, last - 1) : null;
    }
}
