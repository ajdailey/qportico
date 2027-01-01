using System.Collections.Immutable;
using Avalonia.Media.Imaging;
using QPortico.App.View;
using QPortico.Core.Terminal;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Terminal;

/// <summary>
/// One bitmap for each picture of the frame that shows and of the two that can follow it: one the UI thread
/// has taken and one that waits. A frame has at most 64 MB of pictures, so the cache has at most three times
/// that, whatever the zoom. The session's worker makes the bitmaps, and the lock is not held meanwhile.
/// </summary>
/// <remarks>
/// A bitmap of the frame that shows is freed only on the UI thread, which also paints, so none goes while it is
/// painted.
/// </remarks>
/// <param name="make">Makes a bitmap; null for the usual way.</param>
internal sealed class PictureCache(Func<TerminalPicture, Bitmap>? make = null) : IPictureCache
{
    /// <summary>The frames prepared and not shown yet.</summary>
    private const int _mostComing = 2;

    private readonly Func<TerminalPicture, Bitmap> _make = make ?? PictureBitmap.Create;
    private readonly Lock _lock = new();

    // By the object: the terminal numbers its pictures again after a full reset.
    private readonly Dictionary<TerminalPicture, Bitmap> _bitmaps = new(
        ReferenceEqualityComparer.Instance
    );
    private readonly List<ImmutableArray<PicturePlace>> _coming = [];
    private ImmutableArray<PicturePlace> _shown = [];
    private bool _isOpen = true;
    private bool _isClosed;

    /// <summary>Counts how often the cache was emptied, so a bitmap begun before is not kept.</summary>
    private int _generation;

    /// <summary>The number of bitmaps.</summary>
    internal int Count
    {
        get
        {
            lock (_lock)
            {
                return _bitmaps.Count;
            }
        }
    }

    /// <inheritdoc/>
    public void Prepare(TerminalFrame frame)
    {
        List<TerminalPicture> missing;
        List<Bitmap> unused;
        int generation;
        lock (_lock)
        {
            if (!_isOpen)
            {
                return;
            }
            if (_coming.Count == _mostComing)
            {
                _coming.RemoveAt(0);
            }
            _coming.Add(frame.Pictures);
            unused = TakeUnused();
            missing =
            [
                .. frame
                    .Pictures.Select(place => place.Picture)
                    .OfType<TerminalPicture>()
                    .Distinct<TerminalPicture>(ReferenceEqualityComparer.Instance)
                    .Where(picture => !_bitmaps.ContainsKey(picture)),
            ];
            generation = _generation;
        }
        // First, so that old and new ones do not add up.
        unused.ForEach(bitmap => bitmap.Dispose());
        foreach (var picture in missing)
        {
            var bitmap = _make(picture);
            if (!TryKeep(picture, bitmap, generation))
            {
                bitmap.Dispose();
                return;
            }
        }
    }

    /// <summary>Notes the frame that shows from now on. Call it on the UI thread.</summary>
    /// <param name="frame">The frame.</param>
    internal void Show(TerminalFrame frame)
    {
        List<Bitmap> unused;
        lock (_lock)
        {
            if (!_isOpen)
            {
                return;
            }
            // Those before it are never shown.
            _coming.RemoveRange(0, _coming.IndexOf(frame.Pictures) + 1);
            _shown = frame.Pictures;
            unused = TakeUnused();
        }
        unused.ForEach(bitmap => bitmap.Dispose());
    }

    /// <summary>
    /// Returns the bitmap of a picture of the frame that shows, or null while there is none. It stays valid
    /// until the UI thread shows another frame.
    /// </summary>
    /// <param name="picture">The picture.</param>
    internal Bitmap? Find(TerminalPicture picture)
    {
        lock (_lock)
        {
            return _bitmaps.GetValueOrDefault(picture);
        }
    }

    /// <summary>Opens the cache, or empties it while the terminal is hidden. Call it on the UI thread.</summary>
    /// <param name="open">True while the terminal shows.</param>
    internal void SetOpen(bool open)
    {
        List<Bitmap> unused;
        lock (_lock)
        {
            _isOpen = open && !_isClosed;
            if (_isOpen)
            {
                return;
            }
            _generation++;
            _coming.Clear();
            _shown = [];
            unused = TakeUnused();
        }
        unused.ForEach(bitmap => bitmap.Dispose());
    }

    /// <inheritdoc/>
    public void Close()
    {
        lock (_lock)
        {
            _isClosed = true;
        }
        SetOpen(false);
    }

    private bool TryKeep(TerminalPicture picture, Bitmap bitmap, int generation)
    {
        lock (_lock)
        {
            return generation == _generation && _bitmaps.TryAdd(picture, bitmap);
        }
    }

    /// <summary>Removes the bitmaps that no frame needs. The caller holds the lock and disposes them.</summary>
    private List<Bitmap> TakeUnused()
    {
        if (_bitmaps.Count == 0)
        {
            return [];
        }
        var used = _coming
            .Append(_shown)
            .SelectMany(places => places)
            .Select(place => place.Picture)
            .ToHashSet<object?>(ReferenceEqualityComparer.Instance);
        var unused = _bitmaps.Where(entry => !used.Contains(entry.Key)).ToList();
        unused.ForEach(entry => _bitmaps.Remove(entry.Key));
        return [.. unused.Select(entry => entry.Value)];
    }
}
