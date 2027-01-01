namespace QPortico.Terminal.Engine;

/// <summary>The part of the screen that scrolls. All values are inclusive and count from 0.</summary>
/// <param name="Top">The first row.</param>
/// <param name="Bottom">The last row.</param>
/// <param name="Left">The first column.</param>
/// <param name="Right">The last column.</param>
internal readonly record struct Margins(int Top, int Bottom, int Left, int Right)
{
    /// <summary>The number of columns.</summary>
    internal int Width => Right + 1 - Left;

    /// <summary>True for a row inside.</summary>
    /// <param name="line">The row.</param>
    internal bool HasLine(int line) => line >= Top && line <= Bottom;

    /// <summary>True for a column inside.</summary>
    /// <param name="column">The column.</param>
    internal bool HasColumn(int column) => column >= Left && column <= Right;
}
