namespace QPortico.Terminal.Engine;

/// <summary>The rows of a wrapped line that are searched together.</summary>
/// <param name="First">The first row.</param>
/// <param name="End">The row after the last one.</param>
/// <param name="IsCut">True when the line has rows before the first one.</param>
internal readonly record struct LinePart(long First, long End, bool IsCut);

/// <summary>
/// Cuts the wrapped lines into parts, because a program can print a line that fills the scrollback. A
/// line is cut before each row whose number is a multiple of <see cref="Rows"/> once it has as many
/// rows before it. So the parts are the same wherever a search starts.
/// </summary>
/// <param name="rows">The rows.</param>
/// <param name="screen">The screen, for its width.</param>
/// <param name="cells">The cells of a part; the first part of a line has less than twice as many.</param>
internal sealed class LineParts(RowSpace rows, Screen screen, int cells = LineParts.Cells)
{
    /// <summary>The cells of a part, unless a test sets fewer.</summary>
    internal const int Cells = 4096;

    /// <summary>The rows of a part.</summary>
    private int Rows => Math.Max(1, cells / screen.Columns);

    /// <summary>Finds the part that holds a row.</summary>
    /// <param name="number">The number of an existing row.</param>
    internal LinePart At(long number)
    {
        var size = Rows;
        var start = number;
        // Back to the start of the line, or as far as it can matter.
        while (start > number - 2L * size && rows.Continues(start - 1))
        {
            start--;
        }
        var cut = number / size * size;
        var isCut = cut >= start + size;
        var first = isCut ? cut : start;
        var last = isCut ? cut + size : (first + 2L * size - 1) / size * size;
        var end = number + 1;
        while (end < last && rows.Continues(end - 1))
        {
            end++;
        }
        return new LinePart(first, end, isCut);
    }
}
