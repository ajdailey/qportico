using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Copies the pixels of older pictures into a new one where it is transparent, because a cell shows
/// one picture only. Each older picture keeps its own memory.
/// </summary>
/// <param name="picture">The new picture.</param>
/// <param name="cell">The size of its cells.</param>
/// <param name="store">The older pictures.</param>
/// <param name="receiver">Gives memory. Without it for a tile, its pixels are left out.</param>
/// <param name="budget">Counts the work.</param>
internal sealed class OlderPixels(
    DecodedPicture picture,
    CellPixels cell,
    PictureStore store,
    IPictureReceiver receiver,
    WorkBudget budget
)
{
    /// <summary>For each older picture the number here of each of its colors, 0 until it is needed.</summary>
    private readonly Dictionary<uint, ushort[]> _numbers = [];
    private ColorTable? _colors;

    /// <summary>What paints when there is no room for a color. A painted picture has a color.</summary>
    private ushort _last = 1;

    /// <summary>Copies what a cell showed before.</summary>
    /// <param name="column">The column of cells in the new picture.</param>
    /// <param name="row">The row of cells there.</param>
    /// <param name="part">The part the cell showed.</param>
    internal void Add(int column, int row, PicturePart part)
    {
        if (store.Find(part.Picture) is not { } older)
        {
            return;
        }
        budget.Add(cell.Height * WorkBudget.PixelRow);
        var (x, y) = (column * cell.Width, row * cell.Height);
        var width = Math.Min(cell.Width, SixelCanvas.MostSide - x);
        Span<ushort> pixels = stackalloc ushort[width];
        Span<ushort> found = stackalloc ushort[older.Cell.Width];
        for (var line = 0; line < cell.Height && y + line < SixelCanvas.MostSide; line++)
        {
            picture.Read(x, y + line, pixels);
            if (!pixels.Contains(ColorTable.Transparent))
            {
                continue;
            }
            older.Pixels.Read(
                part.Column * older.Cell.Width,
                part.Row * older.Cell.Height + Scale(line, cell.Height, older.Cell.Height),
                found
            );
            if (!found.ContainsAnyExcept(ColorTable.Transparent))
            {
                continue;
            }
            budget.Add(WorkBudget.PixelRow + width);
            for (var i = 0; i < width; i++)
            {
                pixels[i] =
                    pixels[i] == ColorTable.Transparent
                        ? NumberOf(older, found[Scale(i, cell.Width, older.Cell.Width)])
                        : ColorTable.Transparent;
            }
            picture.Write(x, y + line, pixels, TakesTile);
        }
    }

    /// <summary>Gives the picture its new colors. Call it after the last cell.</summary>
    internal void End()
    {
        if (_colors != null)
        {
            picture.Recolor(_colors);
        }
    }

    /// <summary>The pixel at the same place in a cell of another size.</summary>
    private static int Scale(int at, int size, int otherSize) =>
        (2 * at + 1) * otherSize / (2 * size);

    private ushort NumberOf(StoredPicture older, ushort number)
    {
        if (number == ColorTable.Transparent)
        {
            return number;
        }
        if (!_numbers.TryGetValue(older.Number, out var numbers))
        {
            numbers = new ushort[older.Pixels.Colors.Length];
            _numbers.Add(older.Number, numbers);
            budget.Add(numbers.Length / WorkBudget.PixelsPerCell);
        }
        ref var found = ref numbers[number];
        if (found == ColorTable.Transparent)
        {
            if (_colors == null)
            {
                _colors = new ColorTable(picture.Colors);
                budget.Add(_colors.Count);
            }
            var color = older.Pixels.Colors[number];
            if (_colors.Has(color) || !_colors.IsFull && receiver.TryTake(sizeof(uint)))
            {
                _last = _colors.Find(color);
            }
            found = _last;
        }
        return found;
    }

    private bool TakesTile()
    {
        budget.Add(WorkBudget.Tile);
        return receiver.TryTake(SixelCanvas.TileBytes);
    }
}
