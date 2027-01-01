using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The columns where a tab ends. It holds them for the widest screen, so a new width changes none.
/// </summary>
internal sealed class TabStops
{
    private const int Distance = 8;

    private readonly bool[] _stops = Default();

    /// <summary>Sets a stop every eight columns.</summary>
    internal void Reset() => Default().CopyTo(_stops, 0);

    /// <summary>Removes all stops.</summary>
    internal void Clear() => Array.Clear(_stops);

    /// <summary>Sets or removes one stop.</summary>
    /// <param name="column">The column.</param>
    /// <param name="stop">True to set it.</param>
    internal void Set(int column, bool stop) => _stops[column] = stop;

    /// <summary>The next stop, or the last column of the range.</summary>
    /// <param name="column">Where to start; the result is to the right of it.</param>
    /// <param name="last">The last column of the range.</param>
    internal int Next(int column, int last)
    {
        if (column >= last)
        {
            return column;
        }
        var found = _stops.AsSpan(column + 1, last - column).IndexOf(true);
        return found < 0 ? last : column + 1 + found;
    }

    /// <summary>The stop before a column, or the first column of the range.</summary>
    /// <param name="column">Where to start; the result is to the left of it.</param>
    /// <param name="first">The first column of the range.</param>
    internal int Previous(int column, int first)
    {
        if (column <= first)
        {
            return column;
        }
        var found = _stops.AsSpan(first, column - first).LastIndexOf(true);
        return found < 0 ? first : first + found;
    }

    private static bool[] Default()
    {
        var stops = new bool[TerminalSize.Largest];
        for (var column = 0; column < stops.Length; column += Distance)
        {
            stops[column] = true;
        }
        return stops;
    }
}
