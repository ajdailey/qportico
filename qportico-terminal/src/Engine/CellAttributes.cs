namespace QPortico.Terminal.Engine;

/// <summary>The bits of <see cref="CellStyle.Attributes"/>.</summary>
internal static class CellAttributes
{
    internal const uint Bold = 1 << 0;
    internal const uint Dim = 1 << 1;
    internal const uint Italic = 1 << 2;

    /// <summary>A single line, or the shape in <see cref="Shape"/>.</summary>
    internal const uint Underline = 1 << 3;

    /// <summary>SGR 5 and 6 alike.</summary>
    internal const uint Blink = 1 << 4;
    internal const uint Inverse = 1 << 5;
    internal const uint Hidden = 1 << 6;
    internal const uint Strikethrough = 1 << 7;

    /// <summary>Independent of <see cref="Underline"/>, as in xterm; SGR 24 ends both.</summary>
    internal const uint DoubleUnderline = 1 << 8;
    internal const uint Overline = 1 << 9;

    /// <summary>
    /// The shape of <see cref="Underline"/>: 0 for a straight line, else 1 to 3 for SGR
    /// <c>4:3</c> to <c>4:5</c>, curly, dotted and dashed.
    /// </summary>
    internal const uint Shape = 3 << ShapeShift;

    /// <summary>Where <see cref="Shape"/> starts.</summary>
    internal const int ShapeShift = 10;

    /// <summary>All that SGR 24 ends.</summary>
    internal const uint AnyUnderline = Underline | DoubleUnderline | Shape;
}
