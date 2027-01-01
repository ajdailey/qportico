using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The pixels of a picture whose data is complete. <see cref="OlderPixels"/> can add some while the
/// picture is placed; after that nothing changes it, so any thread may read it.
/// </summary>
/// <param name="width">The columns in pixels, 1 to <see cref="SixelCanvas.MostSide"/>.</param>
/// <param name="height">The rows in pixels, likewise.</param>
/// <param name="rows">
/// The rows of tiles from the top. A missing row or tile has no painted pixel, and rows at the end
/// can be left out.
/// </param>
/// <param name="colors">
/// The color of each number, as 0xAARRGGBB; empty for a picture that had no room in memory.
/// </param>
/// <param name="fillWidth">The columns that are filled where they are not painted.</param>
/// <param name="fillHeight">The rows that are filled.</param>
/// <param name="fill">The number that fills them; <see cref="ColorTable.Transparent"/> leaves them.</param>
internal sealed class DecodedPicture(
    int width,
    int height,
    List<ushort[]?[]?> rows,
    uint[] colors,
    int fillWidth,
    int fillHeight,
    ushort fill
)
{
    private int _tiles = rows.Sum(row => row?.Count(tile => tile != null) ?? 0);

    /// <summary>The columns in pixels.</summary>
    internal int Width { get; private set; } = width;

    /// <summary>The rows in pixels.</summary>
    internal int Height { get; private set; } = height;

    /// <summary>The color of each number, as 0xAARRGGBB; 0 for a pixel that is not painted.</summary>
    internal ReadOnlySpan<uint> Colors => colors;

    /// <summary>True when there was no memory for the pixels. Only the size is known.</summary>
    internal bool IsMissing => colors.Length == 0;

    /// <summary>The bytes of the pixels and colors.</summary>
    internal long Bytes =>
        (long)_tiles * SixelCanvas.TileBytes + (long)colors.Length * sizeof(uint);

    /// <summary>
    /// Writes all pixels row by row as 0xAARRGGBB. One that is not painted is 0; all others are
    /// opaque.
    /// </summary>
    /// <param name="pixels">Takes at least <see cref="Width"/> times <see cref="Height"/> pixels.</param>
    /// <exception cref="ArgumentException">There is too little room.</exception>
    internal void CopyTo(Span<uint> pixels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixels.Length, Width * Height, nameof(pixels));
        Span<ushort> numbers = stackalloc ushort[Width];
        for (var y = 0; y < Height; y++, pixels = pixels[Width..])
        {
            Read(0, y, numbers);
            for (var x = 0; x < numbers.Length; x++)
            {
                pixels[x] = colors[numbers[x]];
            }
        }
    }

    /// <summary>Reads the numbers of pixels in one row.</summary>
    /// <param name="x">The first column.</param>
    /// <param name="y">The row.</param>
    /// <param name="numbers">
    /// Receives them; <see cref="ColorTable.Transparent"/> also for a place outside the picture.
    /// </param>
    internal void Read(int x, int y, Span<ushort> numbers)
    {
        numbers.Clear();
        if (y < fillHeight && x < fillWidth)
        {
            numbers[..Math.Min(numbers.Length, fillWidth - x)].Fill(fill);
        }
        if (RowOf(y) is not { } row)
        {
            return;
        }
        while (!numbers.IsEmpty && x / SixelCanvas.TileWidth < row.Length)
        {
            var part = numbers[..Math.Min(LeftInTile(x), numbers.Length)];
            if (row[x / SixelCanvas.TileWidth] is { } tile)
            {
                var source = tile.AsSpan(PlaceInTile(x, y), part.Length);
                for (var i = 0; i < part.Length; i++)
                {
                    part[i] = source[i] == ColorTable.Transparent ? part[i] : source[i];
                }
            }
            numbers = numbers[part.Length..];
            x += part.Length;
        }
    }

    /// <summary>Tells whether an area has a painted or filled pixel.</summary>
    /// <param name="x">The first column.</param>
    /// <param name="y">The first row.</param>
    /// <param name="size">The columns and rows.</param>
    internal bool IsPainted(int x, int y, CellPixels size)
    {
        if (fill != ColorTable.Transparent && x < fillWidth && y < fillHeight)
        {
            return true;
        }
        // Tile by tile, because most cells of a picture with little in it have none.
        for (var line = y; line < y + size.Height; )
        {
            var lines = Math.Min(
                SixelCanvas.TileHeight - line % SixelCanvas.TileHeight,
                y + size.Height - line
            );
            var row = RowOf(line);
            for (var at = x; at < x + size.Width && at / SixelCanvas.TileWidth < row?.Length; )
            {
                var length = Math.Min(LeftInTile(at), x + size.Width - at);
                if (
                    row[at / SixelCanvas.TileWidth] is { } tile
                    && IsPainted(tile, PlaceInTile(at, line), length, lines)
                )
                {
                    return true;
                }
                at += length;
            }
            line += lines;
        }
        return false;
    }

    /// <summary>
    /// Changes pixels in one row. The picture grows when they are outside of it.
    /// </summary>
    /// <param name="x">The first column.</param>
    /// <param name="y">The row, below <see cref="SixelCanvas.MostSide"/>.</param>
    /// <param name="numbers">
    /// The numbers, up to <see cref="SixelCanvas.MostSide"/>. A transparent one changes nothing.
    /// </param>
    /// <param name="takesTile">Asked before a tile is added; false leaves its pixels out.</param>
    internal void Write(int x, int y, ReadOnlySpan<ushort> numbers, Func<bool> takesTile)
    {
        while (rows.Count <= y / SixelCanvas.TileHeight)
        {
            rows.Add(null);
        }
        var row = rows[y / SixelCanvas.TileHeight] ?? [];
        if (row.Length * SixelCanvas.TileWidth < x + numbers.Length)
        {
            Array.Resize(ref row, SixelCanvas.TilesFor(x + numbers.Length));
        }
        rows[y / SixelCanvas.TileHeight] = row;
        while (!numbers.IsEmpty)
        {
            var part = numbers[..Math.Min(LeftInTile(x), numbers.Length)];
            var painted = part.LastIndexOfAnyExcept(ColorTable.Transparent) + 1;
            ref var tile = ref row[x / SixelCanvas.TileWidth];
            if (painted > 0 && tile == null && takesTile())
            {
                tile = new ushort[SixelCanvas.TileWidth * SixelCanvas.TileHeight];
                _tiles++;
            }
            if (painted > 0 && tile != null)
            {
                var target = tile.AsSpan(PlaceInTile(x, y), painted);
                for (var i = 0; i < painted; i++)
                {
                    target[i] = part[i] == ColorTable.Transparent ? target[i] : part[i];
                }
                Width = Math.Max(Width, x + painted);
                Height = Math.Max(Height, y + 1);
            }
            numbers = numbers[part.Length..];
            x += part.Length;
        }
    }

    /// <summary>Adds colors.</summary>
    /// <param name="table">All colors, which start with those there are.</param>
    internal void Recolor(ColorTable table) => colors = table.ToArray();

    private static bool IsPainted(ushort[] tile, int from, int length, int lines)
    {
        for (; lines > 0; lines--, from += SixelCanvas.TileWidth)
        {
            if (tile.AsSpan(from, length).ContainsAnyExcept(ColorTable.Transparent))
            {
                return true;
            }
        }
        return false;
    }

    private static int LeftInTile(int x) => SixelCanvas.TileWidth - x % SixelCanvas.TileWidth;

    private static int PlaceInTile(int x, int y) =>
        y % SixelCanvas.TileHeight * SixelCanvas.TileWidth + x % SixelCanvas.TileWidth;

    private ushort[]?[]? RowOf(int y) =>
        y / SixelCanvas.TileHeight < rows.Count ? rows[y / SixelCanvas.TileHeight] : null;
}
