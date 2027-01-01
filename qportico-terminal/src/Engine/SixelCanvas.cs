using System.Numerics;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The pixels of a picture while its data arrives. Memory is taken in tiles, and only for one with a
/// painted pixel: a size, blanks and new bands take none. Without memory only the size is kept.
/// </summary>
/// <param name="receiver">Has the memory and the room; what goes past the right edge is cut.</param>
/// <param name="budget">Counts the work.</param>
internal sealed class SixelCanvas(IPictureReceiver receiver, WorkBudget budget)
{
    /// <summary>The longest side of a picture in pixels. What goes past it is cut.</summary>
    internal const int MostSide = 4096;

    /// <summary>The columns of a tile.</summary>
    internal const int TileWidth = 64;

    /// <summary>The rows of a tile, a multiple of <see cref="BandHeight"/>.</summary>
    internal const int TileHeight = 60;

    /// <summary>The bytes of a tile.</summary>
    internal const int TileBytes = TileWidth * TileHeight * sizeof(ushort);

    private const int BandHeight = 6;

    private readonly int _mostWidth = receiver.MostWidth;
    private readonly List<ushort[]?[]?> _rows = [];
    private int _column;
    private int _top;

    /// <summary>The tiles of the band; null until one of its pixels is painted.</summary>
    private ushort[]?[]? _row;
    private int _leastWidth;
    private int _leastHeight;
    private int _width;
    private int _height;
    private bool _started;
    private ushort _fill;

    /// <summary>True when there was no memory for the pixels.</summary>
    internal bool IsMissing { get; private set; }

    /// <summary>The tiles that fit a number of columns.</summary>
    /// <param name="columns">The columns in pixels.</param>
    internal static int TilesFor(int columns) => (columns + TileWidth - 1) / TileWidth;

    /// <summary>
    /// Gives the picture a least size. It has no effect after the first sixel, or when a side is
    /// over <see cref="MostSide"/>.
    /// </summary>
    /// <param name="width">The columns.</param>
    /// <param name="height">The rows.</param>
    internal void SetSize(int width, int height)
    {
        if (_started || width > MostSide || height > MostSide)
        {
            return;
        }
        _leastWidth = Math.Max(_leastWidth, Math.Min(width, _mostWidth));
        _leastHeight = Math.Max(_leastHeight, height);
    }

    /// <summary>Comes before the first sixel, a blank one included.</summary>
    /// <param name="fill">The number that fills the least size.</param>
    internal void Start(ushort fill)
    {
        _started = true;
        _fill = fill;
    }

    /// <summary>Goes to the start of the band.</summary>
    internal void Return() => _column = 0;

    /// <summary>Goes to the start of the next band.</summary>
    internal void NextBand()
    {
        _column = 0;
        _top = Math.Min(_top + BandHeight, MostSide);
        _row = null;
    }

    /// <summary>Paints a sixel and moves past it.</summary>
    /// <param name="bits">Its pixels; the lowest bit is the top one.</param>
    /// <param name="count">How often, at least once.</param>
    /// <param name="number">The number of the color.</param>
    internal void Paint(int bits, int count, ushort number)
    {
        var column = _column;
        count = Math.Min(count, _mostWidth - column);
        _column = column + count;
        bits &= (1 << Math.Min(MostSide - _top, BandHeight)) - 1;
        if (bits == 0 || count == 0)
        {
            budget.Add(1);
            return;
        }
        budget.Add(1 + count * BandHeight / WorkBudget.PixelsPerCell);
        _width = Math.Max(_width, _column);
        _height = Math.Max(_height, _top + BitOperations.Log2((uint)bits) + 1);
        if (IsMissing)
        {
            return;
        }
        _row ??= TakeRow();
        var first = _top % TileHeight * TileWidth;
        while (count > 0)
        {
            var tile = _row[column / TileWidth] ??= TakeTile();
            if (tile == null)
            {
                return;
            }
            var at = column % TileWidth;
            var length = Math.Min(TileWidth - at, count);
            Paint(tile, first + at, bits, length, number);
            column += length;
            count -= length;
        }
    }

    /// <summary>Gives up the pixels, because there is no memory for them.</summary>
    internal void GiveUp()
    {
        IsMissing = true;
        _rows.Clear();
        _row = null;
        receiver.Drop();
    }

    /// <summary>
    /// Hands over the pixels without a copy; the canvas must not be used after it.
    /// </summary>
    /// <param name="colors">The colors.</param>
    /// <returns>Null when nothing of the picture exists.</returns>
    internal DecodedPicture? Finish(SixelColors colors)
    {
        var width = Math.Max(_leastWidth, _width);
        var height = Math.Max(_leastHeight, _height);
        if (!_started || width == 0 || height == 0)
        {
            return null;
        }
        return new DecodedPicture(
            width,
            height,
            _rows,
            IsMissing ? [] : colors.Table.ToArray(),
            _leastWidth,
            _leastHeight,
            _fill
        );
    }

    private static void Paint(ushort[] tile, int at, int bits, int length, ushort number)
    {
        for (; bits != 0; bits >>= 1, at += TileWidth)
        {
            if ((bits & 1) == 0)
            {
                continue;
            }
            if (length == 1)
            {
                tile[at] = number;
            }
            else
            {
                tile.AsSpan(at, length).Fill(number);
            }
        }
    }

    private ushort[]?[] TakeRow()
    {
        var index = _top / TileHeight;
        while (_rows.Count <= index)
        {
            _rows.Add(null);
        }
        return _rows[index] ??= new ushort[]?[TilesFor(_mostWidth)];
    }

    private ushort[]? TakeTile()
    {
        if (!receiver.TryTake(TileBytes))
        {
            GiveUp();
            return null;
        }
        budget.Add(WorkBudget.Tile);
        return new ushort[TileWidth * TileHeight];
    }
}
