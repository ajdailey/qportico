using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>A match by the numbers of its cells, counted from the first cell of the oldest row.</summary>
/// <param name="Cells">The cells, both of a wide character.</param>
internal sealed record ReferenceMatch(int[] Cells)
{
    internal int Start => Cells[0];
}

/// <summary>
/// A simple search to compare with. It reads all rows through the view, joins the wrapped ones, and
/// tries each character of each line in turn. .NET composes the text of each cell; the texts of the
/// tests have no character over two cells. It moves the view and the selection.
/// </summary>
internal static class ReferenceSearch
{
    /// <summary>Finds all matches, oldest first.</summary>
    internal static List<ReferenceMatch> All(TestTerminal terminal, TerminalSearch search)
    {
        var rows = Rows(terminal);
        var matches = new List<ReferenceMatch>();
        for (var (first, row) = (0, 0); row < rows.Count; row++)
        {
            if (!rows[row].Wrapped || row == rows.Count - 1)
            {
                var (text, cells) = Line(terminal, rows, first, row);
                matches.AddRange(InLine(text.TrimEnd(' '), cells, search));
                first = row + 1;
            }
        }
        return matches;
    }

    /// <summary>Joins rows from the last one up, because the text behind a gap tells it.</summary>
    private static (string Text, List<int[]> Cells) Line(
        TestTerminal terminal,
        List<(TerminalCell[] Cells, bool Wrapped)> rows,
        int first,
        int last
    )
    {
        var columns = terminal.Emulator.Size.Columns;
        var (after, cells) = ("", new List<int[]>());
        for (var row = last; row >= first; row--)
        {
            var hasGap = row < last && HasGap(terminal, rows, row, last, after);
            var (text, taken) = (new StringBuilder(), new List<int[]>());
            for (var column = 0; column < (hasGap ? columns - 1 : columns); column++)
            {
                var (cell, at) = (rows[row].Cells[column], row * columns + column);
                if (cell.Width == 0)
                {
                    continue;
                }
                var shown = Visible(cell.Text) ?? new string(' ', cell.Width);
                text.Append(shown);
                int[] both = cell.Width == 2 ? [at, at + 1] : [at];
                taken.AddRange(Enumerable.Repeat(both, shown.Length));
            }
            (after, cells) = (text + after, [.. taken, .. cells]);
        }
        return (after, cells);
    }

    /// <summary>The cells the frames mark, or only those of the current match.</summary>
    internal static List<int> Marked(TestTerminal terminal, TerminalStyle style)
    {
        var columns = terminal.Emulator.Size.Columns;
        return
        [
            .. Rows(terminal, isMarked: true)
                .SelectMany(
                    (row, number) =>
                        row.Cells.Select(
                            (cell, column) => (cell.Style, At: number * columns + column)
                        )
                )
                .Where(cell => cell.Style.HasFlag(style))
                .Select(cell => cell.At),
        ];
    }

    private static List<(TerminalCell[] Cells, bool Wrapped)> Rows(
        TestTerminal terminal,
        bool isMarked = false
    )
    {
        var offset = terminal.Frame.ScrollOffset;
        var rows = new List<(TerminalCell[] Cells, bool Wrapped)>();
        for (var above = terminal.Frame.ScrollbackRows; above > 0; above--)
        {
            terminal.Emulator.ScrollTo(above);
            var frame = isMarked ? terminal.MarkedFrame : terminal.Frame;
            rows.Add((frame.Row(0).ToArray(), frame.Wrapped[0]));
        }
        terminal.Emulator.ScrollTo(0);
        var live = isMarked ? terminal.MarkedFrame : terminal.Frame;
        for (var row = 0; row < live.Size.Rows; row++)
        {
            rows.Add((live.Row(row).ToArray(), live.Wrapped[row]));
        }
        terminal.Emulator.ScrollTo(offset);
        return rows;
    }

    /// <summary>
    /// A frame does not tell whether the last cell is one that a wide character left when it wrapped,
    /// but a copy from there to the end of the line does.
    /// </summary>
    private static bool HasGap(
        TestTerminal terminal,
        List<(TerminalCell[] Cells, bool Wrapped)> rows,
        int row,
        int last,
        string after
    )
    {
        if (rows[row].Cells[^1] is not { Width: 1, Text: null })
        {
            return false;
        }
        var offset = terminal.Frame.ScrollOffset;
        var above = terminal.Frame.ScrollbackRows;
        var right = terminal.Emulator.Size.Columns - 1;
        terminal.Emulator.ScrollTo(above - row);
        terminal.Emulator.StartSelection(right, Math.Max(0, row - above), SelectionUnit.Character);
        terminal.Emulator.ScrollTo(above - last);
        terminal.Emulator.ExtendSelection(right, Math.Max(0, last - above));
        var copy = terminal.SelectedText();
        terminal.Emulator.ClearSelection();
        terminal.Emulator.ScrollTo(offset);
        return Visible(copy)!.Length == after.TrimEnd(' ').Length;
    }

    /// <summary>Leaves out the characters that show nothing, and composes the others.</summary>
    private static string? Visible(string? text) =>
        text == null
            ? null
            : string.Concat(
                    text.EnumerateRunes().Where(rune => !IgnorableTable.Contains(rune.Value))
                )
                .Normalize(NormalizationForm.FormC);

    private static IEnumerable<ReferenceMatch> InLine(
        string text,
        List<int[]> cells,
        TerminalSearch search
    )
    {
        // .NET refuses half a character. The patterns here have no mark that belongs to a sign.
        if (!search.Text.Any(char.IsSurrogate))
        {
            search = search with { Text = Visible(search.Text)! };
        }
        for (var at = 0; at < text.Length; )
        {
            var length = LengthAt(text, at, search);
            if (length == 0)
            {
                at++;
                continue;
            }
            yield return new ReferenceMatch([
                .. cells.GetRange(at, length).SelectMany(cell => cell).Distinct(),
            ]);
            var last = cells[at + length - 1];
            while (at < text.Length && cells[at][0] <= last[0])
            {
                at++;
            }
        }
    }

    /// <summary>The length of a match that starts exactly here, or 0.</summary>
    private static int LengthAt(string text, int at, TerminalSearch search)
    {
        if (search.IsPattern)
        {
            var options =
                RegexOptions.CultureInvariant
                | (search.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
            var pattern = search.WholeWord ? $@"\b(?:{search.Text})\b" : search.Text;
            var match = new Regex($@"\G(?:{pattern})", options, TestSettings.Bound).Match(text, at);
            return match.Success ? match.Length : 0;
        }
        var end = at + search.Text.Length;
        if (
            end > text.Length
            || !text[at..end]
                .Equals(
                    search.Text,
                    search.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase
                )
        )
        {
            return 0;
        }
        var isWhole = !IsInWord(text, at) && !IsInWord(text, end);
        return !search.WholeWord || isWhole ? search.Text.Length : 0;
    }

    private static bool IsInWord(string text, int at) =>
        at > 0 && at < text.Length && IsWord(text[at - 1]) && IsWord(text[at]);

    /// <summary>The texts of the tests have no letters outside the first plane.</summary>
    private static bool IsWord(char character) =>
        char.IsLetterOrDigit(character)
        || char.GetUnicodeCategory(character)
            is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark
                or UnicodeCategory.ConnectorPunctuation;
}
