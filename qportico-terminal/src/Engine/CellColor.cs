namespace QPortico.Terminal.Engine;

/// <summary>
/// The colors in a <see cref="CellStyle"/>: 0 is the default color, others have their kind above
/// their value.
/// </summary>
internal static class CellColor
{
    private const uint IsIndexed = 1u << 24;
    private const uint IsDirect = 2u << 24;

    /// <summary>A color of the palette.</summary>
    /// <param name="index">0 to 255.</param>
    internal static uint Indexed(int index) => IsIndexed | (uint)index;

    /// <summary>A color given by its parts, each 0 to 255.</summary>
    /// <param name="red">Red.</param>
    /// <param name="green">Green.</param>
    /// <param name="blue">Blue.</param>
    internal static uint Direct(int red, int green, int blue) =>
        IsDirect | (uint)(red << 16 | green << 8 | blue);

    /// <summary>Gives the index of a palette color, or null for any other one.</summary>
    /// <param name="color">The color.</param>
    internal static int? IndexOf(uint color) =>
        (color & IsIndexed) != 0 ? (int)(color & 0xFF) : null;

    /// <summary>Gives the value of a color that is neither the default nor in the palette.</summary>
    /// <param name="color">The color.</param>
    internal static int? ValueOf(uint color) =>
        (color & IsDirect) != 0 ? (int)(color & 0xFF_FFFF) : null;
}
