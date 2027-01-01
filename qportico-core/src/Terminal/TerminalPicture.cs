namespace QPortico.Core.Terminal;

/// <summary>
/// A picture the program sent. It does not change, so any thread may read it. Untrusted: it can imitate
/// anything inside its cells. All frames of a terminal hold the same object for one picture.
/// </summary>
/// <param name="width">The columns in pixels.</param>
/// <param name="height">The rows in pixels.</param>
/// <param name="cell">The size of a cell when it arrived.</param>
public abstract class TerminalPicture(int width, int height, CellPixels cell)
{
    /// <summary>The columns in pixels, 1 to 4,096.</summary>
    public int Width => width;

    /// <summary>The rows in pixels, 1 to 4,096.</summary>
    public int Height => height;

    /// <summary>
    /// The size of a cell it was made for. The cell in column c and row r of the picture shows the pixels
    /// from c times the width and r times the height on; those past the picture's edge are transparent.
    /// </summary>
    public CellPixels Cell => cell;

    /// <summary>
    /// Writes all pixels row by row as 0xAARRGGBB: opaque, or 0 where nothing is painted.
    /// </summary>
    /// <param name="pixels">Takes at least <see cref="Width"/> times <see cref="Height"/> pixels.</param>
    /// <exception cref="ArgumentException">There is too little room.</exception>
    public abstract void CopyTo(Span<uint> pixels);
}

/// <summary>A rectangle of visible cells that shows a part of a picture.</summary>
/// <param name="Picture">
/// The picture, or null for one that went at a limit or never had memory: show an empty frame.
/// </param>
/// <param name="Column">The first column on the screen.</param>
/// <param name="Row">The first visible row.</param>
/// <param name="Columns">The number of columns.</param>
/// <param name="Rows">The number of rows.</param>
/// <param name="FromColumn">The column of cells in the picture that the first column shows.</param>
/// <param name="FromRow">The row of cells in the picture that the first row shows.</param>
public readonly record struct PicturePlace(
    TerminalPicture? Picture,
    int Column,
    int Row,
    int Columns,
    int Rows,
    int FromColumn,
    int FromRow
);
