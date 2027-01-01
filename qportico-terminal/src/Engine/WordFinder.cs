namespace QPortico.Terminal.Engine;

/// <summary>
/// Finds the word, or the run of blanks, around a position, also across wrapped rows. A colon at the
/// end of a word does not belong to it.
/// </summary>
/// <param name="row">Reads the rows.</param>
/// <param name="rules">The characters of a word.</param>
internal sealed class WordFinder(ShownRow row, WordRules rules)
{
    /// <summary>
    /// The most cells searched in each direction. A program can print a word that fills the
    /// scrollback, and each move of the pointer searches again.
    /// </summary>
    internal const int Longest = 65_536;

    private const uint Colon = ':' | CellText.NarrowText;

    private enum Kind
    {
        Blank,
        Word,
        Other,
    }

    /// <summary>Finds a word. A character of no word is alone.</summary>
    /// <param name="position">A cell.</param>
    /// <returns>The first and the last cell.</returns>
    internal (TextPosition Start, TextPosition End) Around(TextPosition position)
    {
        row.Read(position.Row);
        position = position with { Column = Math.Min(position.Column, row.Length - 1) };
        var kind = EndsWord(position) ? Kind.Other : KindOf(position);
        if (kind == Kind.Other)
        {
            return (position, position);
        }
        var start = position;
        for (var left = Longest; left > 0; left--)
        {
            if (Previous(start) is not { } previous || KindOf(previous) != kind)
            {
                break;
            }
            start = previous;
        }
        // Without the colons that follow it, which belong to the word only when it goes on.
        var (end, last) = (position, position);
        for (var left = Longest; left > 0; left--)
        {
            if (Next(last) is not { } next || KindOf(next) != kind)
            {
                break;
            }
            last = next;
            end = IsColon(last) ? end : last;
        }
        return (start, end);
    }

    /// <summary>Tells whether only colons follow a colon in its word.</summary>
    private bool EndsWord(TextPosition position)
    {
        if (!IsColon(position))
        {
            return false;
        }
        for (var left = Longest; left > 0; left--)
        {
            if (Next(position) is not { } next || KindOf(next) != Kind.Word)
            {
                return true;
            }
            if (!IsColon(next))
            {
                return false;
            }
            position = next;
        }
        return true;
    }

    private bool IsColon(TextPosition position)
    {
        Go(position.Row);
        return row.TextAt(position.Column) == Colon && !row.IsBlank(position.Column);
    }

    private TextPosition? Previous(TextPosition position)
    {
        if (position.Column > 0)
        {
            return position with { Column = position.Column - 1 };
        }
        if (!row.Rows.Continues(position.Row - 1))
        {
            return null;
        }
        Go(position.Row - 1);
        return new TextPosition(row.Number, row.Length - 1);
    }

    private TextPosition? Next(TextPosition position)
    {
        Go(position.Row);
        return position.Column < row.Length - 1 ? position with { Column = position.Column + 1 }
            : row.Continues ? new TextPosition(position.Row + 1, 0)
            : null;
    }

    private Kind KindOf(TextPosition position)
    {
        Go(position.Row);
        var column = position.Column;
        if ((row.TextAt(column) & CellText.Second) != 0)
        {
            column--;
        }
        if (row.IsBlank(column))
        {
            return Kind.Blank;
        }
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        row.Text.Read(row.TextAt(column), scalars);
        return rules.Contains(scalars[0]) ? Kind.Word : Kind.Other;
    }

    private void Go(long number)
    {
        if (row.Number != number)
        {
            row.Read(number);
        }
    }
}
