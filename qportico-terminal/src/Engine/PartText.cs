namespace QPortico.Terminal.Engine;

/// <summary>
/// A copy of the text of a part, see <see cref="SearchText"/>. It does not change, so another
/// thread can read it.
/// </summary>
/// <param name="part">The part.</param>
/// <param name="firstRow">The row of the first character.</param>
/// <param name="chars">The characters.</param>
/// <param name="cells">The cell of each character, see <see cref="PositionOf(long, int)"/>.</param>
/// <param name="start">Where the part starts.</param>
/// <param name="end">Where the part ends.</param>
/// <param name="hash">See <see cref="SearchText.Hash"/>.</param>
internal sealed class PartText(
    LinePart part,
    long firstRow,
    char[] chars,
    int[] cells,
    int start,
    int end,
    int hash
)
{
    /// <summary>What a row takes in the numbers of the cells; more than its columns.</summary>
    internal const int RowStep = 1024;

    /// <summary>The part.</summary>
    internal LinePart Part => part;

    /// <summary>The characters, also those around the part.</summary>
    internal ReadOnlySpan<char> Text => chars;

    /// <summary>The cell of each character.</summary>
    internal ReadOnlySpan<int> Cells => cells;

    /// <summary>Where the part starts.</summary>
    internal int Start => start;

    /// <summary>Where the part ends.</summary>
    internal int End => end;

    /// <summary>See <see cref="SearchText.Hash"/>.</summary>
    internal int Hash => hash;

    /// <summary>Gives the first and the last cell of some characters.</summary>
    /// <param name="found">The characters, at least one.</param>
    internal TextMatch MatchOf(Range found) =>
        new(
            PositionOf(firstRow, cells[found.Start.Value]),
            PositionOf(firstRow, cells[found.End.Value - 1])
        );

    /// <summary>The first character behind the cell of another one.</summary>
    /// <param name="at">The other character.</param>
    internal int EndOfCell(int at)
    {
        var cell = cells[at];
        while (at < cells.Length && cells[at] == cell)
        {
            at++;
        }
        return at;
    }

    /// <summary>The place of a cell; of a wide character, its first cell.</summary>
    /// <param name="firstRow">The row the numbers of the cells start from.</param>
    /// <param name="cell">The number of the cell.</param>
    internal static TextPosition PositionOf(long firstRow, int cell) =>
        new(firstRow + cell / RowStep, cell % RowStep);
}
