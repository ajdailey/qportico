namespace QPortico.Terminal.Engine;

/// <summary>What a cell shows of a picture.</summary>
/// <param name="Picture">
/// The number of the picture in <see cref="PictureStore"/>; 0 for a cell without one. A picture that is
/// gone from there leaves an empty frame.
/// </param>
/// <param name="Column">The column of cells in the picture.</param>
/// <param name="Row">The row of cells in the picture.</param>
internal readonly record struct PicturePart(uint Picture, ushort Column, ushort Row);
