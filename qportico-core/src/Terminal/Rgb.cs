namespace QPortico.Core.Terminal;

/// <summary>A color.</summary>
/// <param name="Value">The color as <c>0xRRGGBB</c>.</param>
public readonly record struct Rgb(int Value)
{
    /// <summary>The red part.</summary>
    public byte R => (byte)(Value >> 16);

    /// <summary>The green part.</summary>
    public byte G => (byte)(Value >> 8);

    /// <summary>The blue part.</summary>
    public byte B => (byte)Value;

    /// <summary>The relative luminance as WCAG defines it, from 0 for black to 1 for white.</summary>
    public double Luminance => 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);

    private static double Linear(byte part)
    {
        var value = part / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
