namespace QPortico.Core.Terminal;

/// <summary>
/// The size of a cell in device pixels. Pictures are divided by it, and programs can ask for it. The
/// default value, 0 by 0, stands for a size that is not told.
/// </summary>
/// <param name="Width">The columns.</param>
/// <param name="Height">The rows.</param>
public readonly record struct CellPixels(int Width, int Height)
{
    /// <summary>The shortest side. It bounds the cells of one picture.</summary>
    public const int Least = 4;

    /// <summary>The longest side.</summary>
    public const int Most = 256;

    /// <summary>The longest side of a screen: the system's terminals store it in 16 bits.</summary>
    public const int MostOfScreen = ushort.MaxValue;

    /// <summary>The cell of a VT340, until the view reports the real one.</summary>
    public static readonly CellPixels Standard = new(10, 20);

    /// <summary>The nearest size from <see cref="Least"/> to <see cref="Most"/>.</summary>
    /// <remarks>Not a property: the text of a record holds its properties, so it would call itself.</remarks>
    public CellPixels Limited() =>
        new(Math.Clamp(Width, Least, Most), Math.Clamp(Height, Least, Most));

    /// <summary>
    /// The size of a screen in pixels, at most <see cref="MostOfScreen"/> on each side; 0 by 0 for the
    /// default value.
    /// </summary>
    /// <param name="size">The size in cells.</param>
    public (int Width, int Height) Of(TerminalSize size)
    {
        // Within the limits no product passes 2^31.
        var cell = this == default ? this : Limited();
        return (
            Math.Min(size.Columns * cell.Width, MostOfScreen),
            Math.Min(size.Rows * cell.Height, MostOfScreen)
        );
    }
}
