using QPortico.Core.Terminal;

namespace QPortico.App.Theme;

/// <summary>The contrast between two colors.</summary>
public static class Contrast
{
    /// <summary>Returns the WCAG contrast ratio, from 1 to 21.</summary>
    /// <param name="one">A color.</param>
    /// <param name="other">Another color.</param>
    public static double Between(Rgb one, Rgb other)
    {
        var (a, b) = (one.Luminance, other.Luminance);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }
}
