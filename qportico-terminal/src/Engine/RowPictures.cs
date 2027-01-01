namespace QPortico.Terminal.Engine;

/// <summary>
/// The parts of pictures in the cells of one row. A row has it only while it shows a picture. Every
/// change tells the store how many cells use each picture.
/// </summary>
/// <param name="columns">The number of cells.</param>
/// <param name="store">
/// The pictures of the terminal; null for a row that is only read, which keeps no picture alive.
/// </param>
internal sealed class RowPictures(int columns, PictureStore? store)
{
    private readonly PicturePart[] _parts = new PicturePart[columns];

    /// <summary>The part in each cell.</summary>
    internal ReadOnlySpan<PicturePart> Parts => _parts;

    /// <summary>The pictures, or null.</summary>
    internal PictureStore? Store => store;

    /// <summary>The number of cells with a part.</summary>
    internal int Count { get; private set; }

    /// <summary>Replaces the parts of cells.</summary>
    /// <param name="column">The first cell.</param>
    /// <param name="parts">The new parts.</param>
    internal void Put(int column, ReadOnlySpan<PicturePart> parts)
    {
        var target = _parts.AsSpan(column, parts.Length);
        // In this order, or a picture that moves is freed.
        Count += Use(parts, 1);
        Count += Use(target, -1);
        parts.CopyTo(target);
    }

    /// <summary>Removes the parts of cells.</summary>
    /// <param name="from">The first cell.</param>
    /// <param name="to">The cell after the last one.</param>
    internal void Clear(int from, int to)
    {
        var target = _parts.AsSpan(from..to);
        Count += Use(target, -1);
        target.Clear();
    }

    /// <summary>The number of cells at the start that show one picture, or none.</summary>
    /// <param name="parts">The parts, at least one.</param>
    private static int RunLength(ReadOnlySpan<PicturePart> parts)
    {
        var count = 1;
        while (count < parts.Length && parts[count].Picture == parts[0].Picture)
        {
            count++;
        }
        return count;
    }

    private int Use(ReadOnlySpan<PicturePart> parts, int sign)
    {
        var cells = 0;
        while (!parts.IsEmpty)
        {
            var length = RunLength(parts);
            if (parts[0].Picture != 0)
            {
                cells += sign * length;
                store?.Use(parts[0].Picture, sign * length);
            }
            parts = parts[length..];
        }
        return cells;
    }
}
