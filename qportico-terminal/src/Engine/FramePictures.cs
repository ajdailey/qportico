using System.Collections.Immutable;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Collects where a frame shows pictures: joins the cells that show consecutive parts of a picture into
/// rectangles. The frame keeps the pictures, so they stay readable after the terminal dropped them. The
/// limit of the pixels bounds what one frame can keep.
/// </summary>
/// <param name="store">The pictures of the terminal; null for none.</param>
internal sealed class FramePictures(PictureStore? store)
{
    /// <summary>The places of a frame. Cells after them have only their mark.</summary>
    internal const int MostPlaces = 1024;

    /// <summary>
    /// The pixels of all pictures of a frame: one of the largest. Others show as empty frames.
    /// </summary>
    internal const long MostPixels = (long)SixelCanvas.MostSide * SixelCanvas.MostSide;

    private readonly ImmutableArray<PicturePlace>.Builder _places =
        ImmutableArray.CreateBuilder<PicturePlace>();

    /// <summary>The number of the picture of each place, because null stands for several.</summary>
    private readonly List<uint> _numbers = [];
    private readonly Dictionary<uint, TerminalPicture?> _pictures = [];

    /// <summary>The places that reach the row before, from left to right.</summary>
    private List<int> _open = [];
    private List<int> _next = [];
    private long _pixels;

    /// <summary>Adds the parts of a row and marks its cells. Call it for each row, from the top.</summary>
    /// <param name="line">The visible row.</param>
    /// <param name="pictures">The parts of the row, of any width; null for none.</param>
    /// <param name="cells">The cells of the frame.</param>
    internal void Add(int line, RowPictures? pictures, Span<TerminalCell> cells)
    {
        _next.Clear();
        var parts = pictures == null ? default : pictures.Parts;
        parts = parts[..Math.Min(parts.Length, cells.Length)];
        var open = 0;
        for (var column = 0; column < parts.Length; )
        {
            var part = parts[column];
            var length = PictureRuns.RunLength(parts[column..]);
            if (part.Picture != 0)
            {
                foreach (ref var cell in cells.Slice(column, length))
                {
                    cell = cell with { Style = cell.Style | TerminalStyle.Picture };
                }
                while (open < _open.Count && _places[_open[open]].Column < column)
                {
                    open++;
                }
                if (open < _open.Count && Continues(_open[open], column, length, part))
                {
                    var place = _places[_open[open]];
                    _places[_open[open]] = place with { Rows = place.Rows + 1 };
                    _next.Add(_open[open]);
                }
                else if (_places.Count < MostPlaces)
                {
                    _next.Add(_places.Count);
                    _numbers.Add(part.Picture);
                    _places.Add(
                        new PicturePlace(
                            Find(part.Picture),
                            column,
                            line,
                            length,
                            1,
                            part.Column,
                            part.Row
                        )
                    );
                }
            }
            column += length;
        }
        (_open, _next) = (_next, _open);
    }

    /// <summary>Gives the places and forgets them.</summary>
    internal ImmutableArray<PicturePlace> Take()
    {
        var places = _places.ToImmutable();
        _places.Clear();
        _numbers.Clear();
        _pictures.Clear();
        _open.Clear();
        _pixels = 0;
        return places;
    }

    private bool Continues(int index, int column, int length, PicturePart part)
    {
        var place = _places[index];
        return (place.Column, place.Columns, place.FromColumn) == (column, length, part.Column)
            && place.FromRow + place.Rows == part.Row
            && _numbers[index] == part.Picture;
    }

    private TerminalPicture? Find(uint number)
    {
        if (!_pictures.TryGetValue(number, out var picture))
        {
            picture = store?.Find(number)?.Shown;
            var pixels = picture == null ? 0 : (long)picture.Width * picture.Height;
            if (_pixels + pixels > MostPixels)
            {
                (picture, pixels) = (null, 0);
            }
            _pixels += pixels;
            _pictures.Add(number, picture);
        }
        return picture;
    }
}
