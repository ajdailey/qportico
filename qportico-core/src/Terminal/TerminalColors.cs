namespace QPortico.Core.Terminal;

/// <summary>The colors a terminal starts with.</summary>
/// <param name="Foreground">Text without a color of its own.</param>
/// <param name="Background">The background without a color of its own.</param>
/// <param name="Cursor">The cursor.</param>
/// <param name="Palette">
/// The 16 numbered colors: black, red, green, yellow, blue, magenta, cyan, white, then their bright
/// forms.
/// </param>
public sealed record TerminalColors(
    Rgb Foreground,
    Rgb Background,
    Rgb Cursor,
    IReadOnlyList<Rgb> Palette
);
