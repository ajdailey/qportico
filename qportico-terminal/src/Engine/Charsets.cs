namespace QPortico.Terminal.Engine;

/// <summary>
/// The four character sets a program can designate, and which one ASCII text uses. A set is ASCII
/// or line drawing.
/// </summary>
/// <param name="Drawing">One bit per set, from G0 in bit 0: line drawing.</param>
/// <param name="Active">The set in use, 0 to 3.</param>
internal readonly record struct Charsets(byte Drawing, byte Active)
{
    /// <summary>What 0x5F to 0x7E show, as xterm draws them; 0x5F is a blank.</summary>
    private const string Shapes = " ◆▒␉␌␍␊°±␤␋┘┐┌└┼⎺⎻─⎼⎽├┤┴┬│≤≥π≠£·";

    /// <summary>True when ASCII text shows line drawing.</summary>
    internal bool IsDrawing => Draws(Active);

    /// <summary>True when a set is line drawing.</summary>
    /// <param name="set">0 to 3.</param>
    internal bool Draws(int set) => (Drawing >> set & 1) != 0;

    /// <summary>Changes a set.</summary>
    /// <param name="set">0 to 3.</param>
    /// <param name="drawing">True for line drawing.</param>
    internal Charsets With(int set, bool drawing) =>
        this with
        {
            Drawing = (byte)(Drawing & ~(1 << set) | (drawing ? 1 << set : 0)),
        };

    /// <summary>The line drawing character for a code point; others stay as they are.</summary>
    /// <param name="scalar">The code point.</param>
    internal static int Shape(int scalar) =>
        scalar is >= '_' and <= '~' ? Shapes[scalar - '_'] : scalar;
}
