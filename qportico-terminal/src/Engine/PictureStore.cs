using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The pictures of one terminal and their memory. Cells and stored rows hold numbers only, so nothing
/// else keeps a picture. It is freed when its last cell and its last run in the scrollback go, at the
/// same byte of the output however that is cut. At a limit the oldest picture goes, and its cells show
/// an empty frame.
/// </summary>
/// <param name="budget">Counts the work.</param>
/// <param name="all">The memory of all terminals; null for no such limit.</param>
/// <param name="mostBytes">The bytes of all pictures, the one being decoded included.</param>
/// <param name="most">The number of pictures.</param>
/// <param name="lastNumber">The highest number. No picture after it shows until a reset.</param>
internal sealed class PictureStore(
    WorkBudget budget,
    PictureBudget? all = null,
    long mostBytes = PictureStore.MostBytes,
    int most = PictureStore.Most,
    uint lastNumber = uint.MaxValue
)
{
    /// <summary>
    /// The bytes, unless a test sets fewer. The largest picture takes about half.
    /// </summary>
    internal const long MostBytes = 64 << 20;

    /// <summary>The pictures, unless a test sets fewer.</summary>
    internal const int Most = 4096;

    private readonly Dictionary<uint, LinkedListNode<StoredPicture>> _pictures = [];

    /// <summary>The same pictures, oldest first.</summary>
    private readonly LinkedList<StoredPicture> _order = [];

    /// <summary>Pictures that nothing showed while <see cref="_isHeld"/>; some can show again.</summary>
    private readonly List<uint> _waiting = [];
    private uint _number;

    /// <summary>The part of <see cref="Bytes"/> for the picture that is not placed yet.</summary>
    private long _pending;
    private long _runs;
    private uint _placing;
    private bool _isHeld;
    private bool _isClosed;

    /// <summary>The bytes of all pictures.</summary>
    internal long Bytes { get; private set; }

    /// <summary>The number of pictures.</summary>
    internal int Count => _order.Count;

    /// <summary>The pictures, oldest first.</summary>
    internal IEnumerable<StoredPicture> Pictures => _order;

    /// <summary>True while the scrollback shows a picture.</summary>
    internal bool HasRuns => _runs > 0;

    /// <summary>Finds a picture.</summary>
    /// <param name="number">The number in a cell.</param>
    /// <returns>Null when it was dropped.</returns>
    internal StoredPicture? Find(uint number) => _pictures.GetValueOrDefault(number)?.Value;

    /// <summary>Takes memory for the picture that arrives, if necessary from older ones.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>False when the other terminals use too much.</returns>
    internal bool TryTake(int bytes)
    {
        while (Bytes + bytes > mostBytes)
        {
            if (!DropOldest())
            {
                return false;
            }
        }
        while (_isClosed || all?.TryTake(bytes) == false)
        {
            if (!DropOldest())
            {
                return false;
            }
        }
        Bytes += bytes;
        _pending += bytes;
        return true;
    }

    /// <summary>Gives back the memory of the picture that was not placed.</summary>
    internal void Drop()
    {
        Give(_pending);
        _pending = 0;
    }

    /// <summary>
    /// Adds the picture whose memory was taken. The caller then gives it to cells, and at the end calls
    /// <see cref="EndPlacing"/>. Until then no picture is freed for want of cells.
    /// </summary>
    /// <param name="pixels">The pixels.</param>
    /// <param name="cell">The size of a cell.</param>
    /// <returns>Its number, or 0 when there is none left.</returns>
    internal uint Add(DecodedPicture pixels, CellPixels cell)
    {
        if (_number == lastNumber)
        {
            Drop();
            return 0;
        }
        _number++;
        Hold();
        if (!pixels.IsMissing)
        {
            var picture = new StoredPicture(_number, pixels, cell);
            _pictures.Add(_number, _order.AddLast(picture));
            _waiting.Add(_number);
            _placing = _number;
        }
        return _number;
    }

    /// <summary>
    /// Ends what <see cref="Add"/> started. The number of pictures is limited here, because the new one
    /// can have replaced another.
    /// </summary>
    internal void EndPlacing()
    {
        // From here on the picture has its own bytes.
        _pending = 0;
        _placing = 0;
        Release();
        while (Count > most)
        {
            DropOldest();
        }
    }

    /// <summary>Keeps pictures that nothing shows, because rows are about to be replaced.</summary>
    internal void Hold() => _isHeld = true;

    /// <summary>Frees the pictures that nothing shows since <see cref="Hold"/>.</summary>
    internal void Release()
    {
        _isHeld = false;
        foreach (var number in _waiting)
        {
            FreeUnused(Find(number));
        }
        _waiting.Clear();
    }

    /// <summary>Counts cells of the screens that show a picture.</summary>
    /// <param name="number">The picture; one that was dropped has no effect.</param>
    /// <param name="cells">The cells added, or less than 0 for those that are gone.</param>
    internal void Use(uint number, int cells)
    {
        budget.Add(WorkBudget.PictureRun + Math.Abs(cells));
        if (Find(number) is { } picture)
        {
            picture.Cells += cells;
            FreeUnused(picture);
        }
    }

    /// <summary>Counts the runs of a stored row.</summary>
    /// <param name="packed">The runs, as <see cref="PictureRuns"/> describes.</param>
    /// <param name="sign">1 for a row that is added, -1 for one that goes.</param>
    internal void UseRuns(ReadOnlySpan<uint> packed, int sign)
    {
        for (var run = 0; run < packed[0]; run++)
        {
            budget.Add(WorkBudget.PictureRun);
            if (Find(PictureRuns.Picture(packed, run)) is { } picture)
            {
                picture.Runs += sign;
                _runs += sign;
                FreeUnused(picture);
            }
        }
    }

    /// <summary>Forgets all runs, because the scrollback was cleared.</summary>
    internal void ForgetRuns()
    {
        for (var node = _order.First; node != null; )
        {
            var picture = node.Value;
            node = node.Next;
            (_runs, picture.Runs) = (_runs - picture.Runs, 0);
            FreeUnused(picture);
        }
    }

    /// <summary>Starts the numbers again. No row may show a picture.</summary>
    internal void Restart() => _number = 0;

    /// <summary>Frees all pictures and takes no further one.</summary>
    internal void Close()
    {
        _isClosed = true;
        Drop();
        while (DropOldest()) { }
    }

    private void FreeUnused(StoredPicture? picture)
    {
        if (picture is not { IsUnused: true })
        {
            return;
        }
        if (_isHeld)
        {
            _waiting.Add(picture.Number);
        }
        else
        {
            Free(picture);
        }
    }

    /// <summary>Drops the oldest picture, but never the one that is being placed.</summary>
    private bool DropOldest()
    {
        if (_order.First?.Value is not { } oldest || oldest.Number == _placing)
        {
            return false;
        }
        Free(oldest);
        return true;
    }

    private void Free(StoredPicture picture)
    {
        _pictures.Remove(picture.Number, out var node);
        _order.Remove(node!);
        _runs -= picture.Runs;
        Give(picture.Pixels.Bytes);
    }

    private void Give(long bytes)
    {
        Bytes -= bytes;
        all?.Give(bytes);
    }
}
