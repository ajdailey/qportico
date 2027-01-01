using QPortico.Core.Terminal;

namespace QPortico.App.Session;

/// <summary>The size of a terminal's screen.</summary>
/// <param name="Cells">The size in cells.</param>
/// <param name="Cell">The size of a cell; the default value when the host must not learn it.</param>
internal readonly record struct ScreenSize(TerminalSize Cells, CellPixels Cell);

/// <summary>The size the view last asked for. Any thread may use it.</summary>
/// <param name="first">The size until the view reports its own.</param>
internal sealed class WantedSize(ScreenSize first)
{
    private readonly Lock _lock = new();
    private ScreenSize _size = first;
    private long _changes;

    /// <summary>The size.</summary>
    internal ScreenSize Size
    {
        get
        {
            lock (_lock)
            {
                return _size;
            }
        }
    }

    /// <summary>How often it changed.</summary>
    internal long Changes
    {
        get
        {
            lock (_lock)
            {
                return _changes;
            }
        }
    }

    /// <summary>Changes the size.</summary>
    /// <param name="size">The size.</param>
    /// <returns>False when it is the same.</returns>
    internal bool Set(ScreenSize size)
    {
        lock (_lock)
        {
            if (_size == size)
            {
                return false;
            }
            _size = size;
            _changes++;
            return true;
        }
    }
}
