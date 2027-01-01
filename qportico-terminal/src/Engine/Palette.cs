using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The colors of a terminal: 256 numbered ones, text, background and cursor. A program can replace
/// each one until a reset or until the user's colors are set again.
/// </summary>
internal sealed class Palette
{
    /// <summary>The numbered colors.</summary>
    internal const int Size = 256;

    private const int Named = 16;
    private const int CubeSide = 6;
    private const int FirstGray = Named + CubeSide * CubeSide * CubeSide;

    /// <summary>
    /// The square root of <c>1.05 * 0.05</c>, less 0.05: the luminance on which black and white text
    /// have the same WCAG contrast.
    /// </summary>
    private const double Middle = 0.17913;

    private readonly Rgb[] _initial = new Rgb[Size];
    private readonly Rgb[] _colors = new Rgb[Size];
    private TerminalColors _start;

    /// <summary>Creates the colors a terminal starts with.</summary>
    /// <param name="colors">The user's colors.</param>
    /// <exception cref="ArgumentException">There are not 16 numbered colors.</exception>
    internal Palette(TerminalColors colors)
    {
        for (var index = Named; index < FirstGray; index++)
        {
            var place = index - Named;
            _initial[index] = new Rgb(
                Level(place / (CubeSide * CubeSide)) << 16
                    | Level(place / CubeSide % CubeSide) << 8
                    | Level(place % CubeSide)
            );
        }
        for (var index = FirstGray; index < Size; index++)
        {
            _initial[index] = new Rgb((8 + 10 * (index - FirstGray)) * 0x010101);
        }
        _start = colors;
        Start(colors);
    }

    /// <summary>The color of text without one.</summary>
    internal Rgb Foreground { get; set; }

    /// <summary>The background of cells without one.</summary>
    internal Rgb Background { get; set; }

    /// <summary>The color of the cursor.</summary>
    internal Rgb Cursor { get; set; }

    /// <summary>
    /// True when the user's background is light, so that black text has more contrast on it than
    /// white. The program's colors do not count.
    /// </summary>
    internal bool IsLight => _start.Background.Luminance > Middle;

    /// <summary>A numbered color.</summary>
    /// <param name="index">0 to 255.</param>
    internal Rgb this[int index]
    {
        get => _colors[index];
        set => _colors[index] = value;
    }

    /// <summary>Sets the user's colors and drops those of the program.</summary>
    /// <param name="colors">The colors.</param>
    /// <exception cref="ArgumentException">There are not 16 numbered colors.</exception>
    internal void Start(TerminalColors colors)
    {
        if (colors.Palette.Count != Named)
        {
            throw new ArgumentException("A palette has 16 colors", nameof(colors));
        }
        _start = colors;
        for (var index = 0; index < Named; index++)
        {
            _initial[index] = colors.Palette[index];
        }
        Reset();
    }

    /// <summary>Drops all colors of the program.</summary>
    internal void Reset()
    {
        ResetNumbered();
        ResetForeground();
        ResetBackground();
        ResetCursor();
    }

    /// <summary>Drops the numbered colors of the program.</summary>
    internal void ResetNumbered() => _initial.CopyTo(_colors, 0);

    /// <summary>Drops one numbered color of the program.</summary>
    /// <param name="index">0 to 255.</param>
    internal void Reset(int index) => _colors[index] = _initial[index];

    /// <summary>Drops the program's color for text.</summary>
    internal void ResetForeground() => Foreground = _start.Foreground;

    /// <summary>Drops the program's color for the background.</summary>
    internal void ResetBackground() => Background = _start.Background;

    /// <summary>Drops the program's color for the cursor.</summary>
    internal void ResetCursor() => Cursor = _start.Cursor;

    private static int Level(int step) => step == 0 ? 0 : 55 + 40 * step;
}
