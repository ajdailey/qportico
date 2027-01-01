using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Which rows show. Scrolled back, the view stays on its rows while output arrives. It is live
/// again after the scrollback was cleared or the other screen was shown.
/// </summary>
/// <param name="screen">The screen.</param>
internal sealed class Viewport(Screen screen)
{
    private readonly RowSpace _rows = new(screen);

    /// <summary>The first row of a view that is scrolled back, or null.</summary>
    private long? _held;
    private int _switches;

    /// <summary>
    /// The number of the first visible row: the oldest one when the scrollback dropped the row held.
    /// </summary>
    internal long Top =>
        _held is { } held && _switches == screen.Switches && held >= screen.Scrollback.ClearedAt
            ? Math.Clamp(held, _rows.First, _rows.Live)
            : _rows.Live;

    /// <summary>The rows between the view and the live screen; 0 for the live screen.</summary>
    internal int Offset => (int)(_rows.Live - Top);

    /// <summary>Scrolls.</summary>
    /// <param name="offset">The new <see cref="Offset"/>, limited to the rows there are.</param>
    internal void ScrollTo(int offset)
    {
        var top = Math.Clamp(_rows.Live - offset, _rows.First, _rows.Live);
        _held = top == _rows.Live ? null : top;
        _switches = screen.Switches;
    }

    /// <summary>Changes the size of the terminal and keeps <see cref="Offset"/>.</summary>
    /// <param name="interpreter">Changes the screen.</param>
    /// <param name="size">The new size.</param>
    internal void Resize(OutputInterpreter interpreter, TerminalSize size)
    {
        var offset = Offset;
        interpreter.Resize(size);
        ScrollTo(offset);
    }
}
