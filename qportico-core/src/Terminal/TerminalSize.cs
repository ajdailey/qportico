namespace QPortico.Core.Terminal;

/// <summary>The size of a terminal screen in character cells.</summary>
public readonly record struct TerminalSize
{
    /// <summary>The largest number of columns or rows.</summary>
    public const int Largest = 1000;

    /// <summary>Creates a size.</summary>
    /// <param name="columns">1 to <see cref="Largest"/>.</param>
    /// <param name="rows">1 to <see cref="Largest"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its range.</exception>
    public TerminalSize(int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, Largest);
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, Largest);
        Columns = columns;
        Rows = rows;
    }

    /// <summary>The number of columns.</summary>
    public int Columns { get; }

    /// <summary>The number of rows.</summary>
    public int Rows { get; }
}
