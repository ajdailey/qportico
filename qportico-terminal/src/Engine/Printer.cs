using System.Globalization;
using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Puts characters on the screen: wrap, insert mode, character sets, width and combining marks.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="scroller">Scrolls when text wraps in the last row.</param>
/// <param name="budget">Counts the cells that insert mode moves.</param>
internal sealed class Printer(Screen screen, Scroller scroller, WorkBudget budget)
{
    private const int None = 0;
    private const int Replacement = 0xFFFD;
    private const int NonJoiner = 0x200C;
    private const int Joiner = 0x200D;

    /// <summary>The last character, while nothing but marks came after it.</summary>
    private int _last;

    /// <summary>The character the sequence being read can repeat.</summary>
    private int _repeatable;

    /// <summary>True while the cell before the cursor holds the character just printed.</summary>
    private bool _joins;

    private Clusters Clusters => screen.Clusters;

    /// <summary>
    /// Ends the text. Call it for everything that is not text, before it acts: a later mark joins
    /// no character, and only the very next sequence can repeat the last one.
    /// </summary>
    internal void Interrupt() => (_repeatable, _last, _joins) = (_last, None, false);

    /// <summary>Prints printable ASCII.</summary>
    /// <param name="text">The characters, at least one.</param>
    internal void Print(ReadOnlySpan<byte> text)
    {
        Clusters.CountPrinted(text.Length);
        if (screen.SingleShift != null || screen.Charsets.IsDrawing)
        {
            for (var at = 0; at < text.Length; at++)
            {
                Place(Shift(text[at]), 1, text.Length - at);
            }
            return;
        }
        _last = text[^1];
        _joins = true;
        while (text.Length > 0)
        {
            StartNextRow(1, text.Length);
            var last = screen.LastTextColumn;
            var left = screen.Margins.Left;
            // Insert mode has no effect left of the margin, so the run ends there.
            var end = screen.Insert && screen.Column < left ? left : last + 1;
            var part = text[..Math.Min(text.Length, end - screen.Column)];
            MakeRoom(part.Length);
            screen.Row.Write(screen.Column, part, screen.Style);
            screen.Advance(screen.Column + part.Length, last);
            text = text[part.Length..];
            if (!screen.Wrap && screen.PendingWrap && text.Length > 0)
            {
                // Without wrap each further character replaces the one in the last column.
                text = text[^1..];
            }
        }
    }

    /// <summary>
    /// Prints any other character. Format characters other than the joiners have no effect, among
    /// them those that change the direction of text. Line separators and noncharacters become
    /// U+FFFD.
    /// </summary>
    /// <param name="scalar">The code point, from U+00A0 up.</param>
    internal void Print(int scalar)
    {
        Clusters.CountPrinted(1);
        var width = WidthTable.Of(scalar);
        if (width == 0)
        {
            if (
                scalar is NonJoiner or Joiner
                || Rune.GetUnicodeCategory(new Rune(scalar)) != UnicodeCategory.Format
            )
            {
                Join(scalar);
            }
            return;
        }
        Place(IsText(scalar) ? Shift(scalar) : Replacement, width, 1);
    }

    /// <summary>
    /// Prints the last character again, without its marks, when nothing came between it and this
    /// sequence.
    /// </summary>
    /// <param name="count">How often; at most once per column.</param>
    internal void Repeat(int count)
    {
        if (_repeatable == None)
        {
            return;
        }
        count = Math.Min(count, screen.Columns);
        budget.Add(WorkBudget.Repeated * count);
        var width = WidthTable.Of(_repeatable);
        for (; count > 0; count--)
        {
            Place(_repeatable, width, count);
        }
        _last = None;
    }

    /// <summary>
    /// U+2028 and U+2029 would break the line where a frame's text is drawn, and noncharacters have
    /// no meaning outside a program.
    /// </summary>
    private static bool IsText(int scalar) =>
        scalar is not (0x2028 or 0x2029 or (>= 0xFDD0 and <= 0xFDEF))
        && (scalar & 0xFFFE) != 0xFFFE;

    /// <summary>Applies the character set, and ends a single shift.</summary>
    private int Shift(int scalar)
    {
        var drawing = screen.SingleShift is { } set
            ? screen.Charsets.Draws(set)
            : screen.Charsets.IsDrawing;
        screen.SingleShift = null;
        return drawing ? Charsets.Shape(scalar) : scalar;
    }

    /// <summary>Prints a character whose set and width are known.</summary>
    /// <param name="scalar">The code point.</param>
    /// <param name="width">1 or 2.</param>
    /// <param name="count">As many of this width follow at once, this one included.</param>
    private void Place(int scalar, int width, int count)
    {
        StartNextRow(width, count);
        var last = screen.LastTextColumn;
        if (screen.Column + width - 1 > last)
        {
            // No room without wrap, or on a screen of one column.
            (_last, _joins) = (None, false);
            return;
        }
        MakeRoom(width);
        screen.Row.Write(screen.Column, scalar, width, screen.Style);
        screen.Advance(screen.Column + width, last);
        (_last, _joins) = (scalar, true);
    }

    /// <summary>Goes to the next row when the character needs it and fits there.</summary>
    private void StartNextRow(int width, int count)
    {
        if (
            !screen.Wrap
            || !screen.PendingWrap && screen.Column + width - 1 <= screen.LastTextColumn
            || width > screen.Margins.Width
        )
        {
            return;
        }
        if (screen.HasFullWidth)
        {
            LeaveGap(screen.Row);
            scroller.Index(continues: true);
        }
        else
        {
            var perRow = screen.Margins.Width / width;
            scroller.Index(rows: (count + perRow - 1) / perRow);
        }
        screen.Return();
    }

    /// <summary>
    /// Notes whether the text leaves the last cell free. Old text there would show, and show as
    /// selected, but be in no copy, so it is blanked. Half a character stays: it belongs to the text
    /// before it.
    /// </summary>
    private void LeaveGap(Row row)
    {
        var last = screen.Columns - 1;
        row.HasGap = !screen.PendingWrap && (row.TextAt(last) & CellText.Second) == 0;
        if (row.HasGap)
        {
            row.Erase(last, screen.Columns, screen.Style.Erased);
        }
    }

    private void MakeRoom(int count)
    {
        if (screen.Insert && screen.Margins.HasColumn(screen.Column))
        {
            var end = screen.Margins.Right + 1;
            screen.Row.Insert(screen.Column, end, count, screen.Style.Erased);
            budget.Add(WorkBudget.Edit * screen.Columns);
        }
    }

    private void Join(int mark)
    {
        if (!_joins)
        {
            return;
        }
        var row = screen.Row;
        var column = screen.PendingWrap ? screen.Column : screen.Column - 1;
        if ((row.TextAt(column) & CellText.Second) != 0)
        {
            column--;
        }
        row.Replace(column, Clusters.Add(row.TextAt(column), mark, screen, budget));
    }
}
