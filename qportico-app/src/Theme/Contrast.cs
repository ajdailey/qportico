using QPortico.Core.Terminal;

namespace QPortico.App.Theme;

/// <summary>The contrast between two colors, and colors that are changed until a text can be read.</summary>
public static class Contrast
{
    /// <summary>The least contrast of a text on its background: WCAG AA for a text of the usual size.</summary>
    public const double Text = 4.5;

    /// <summary>The number of steps from a color to another one.</summary>
    private const int _steps = 20;

    private static readonly Rgb _white = new(0xffffff);
    private static readonly Rgb _black = new(0);

    /// <summary>Returns the WCAG contrast ratio, from 1 to 21.</summary>
    /// <param name="one">A color.</param>
    /// <param name="other">Another color.</param>
    public static double Between(Rgb one, Rgb other)
    {
        var (a, b) = (one.Luminance, other.Luminance);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>Returns what shows of a color that lets a background through.</summary>
    /// <param name="color">The color.</param>
    /// <param name="ground">The background.</param>
    /// <param name="opacity">From 0 to 1.</param>
    public static Rgb Over(Rgb color, Rgb ground, double opacity) => Mix(ground, color, opacity);

    /// <summary>
    /// Moves the color of a text toward white or black, whichever is clearer, until it can be read on every
    /// background.
    /// </summary>
    /// <param name="text">The color.</param>
    /// <param name="grounds">The backgrounds, all light or all dark.</param>
    public static Rgb Readable(Rgb text, params IReadOnlyList<Rgb> grounds) =>
        Step(text, On(grounds[0]), color => grounds.All(ground => Between(color, ground) >= Text));

    /// <summary>Moves a background toward another one until every text can be read on it.</summary>
    /// <param name="ground">The background.</param>
    /// <param name="end">A background on which the texts can be read.</param>
    /// <param name="texts">The colors of the texts, and how much of each shows.</param>
    public static Rgb Ground(
        Rgb ground,
        Rgb end,
        params IReadOnlyList<(Rgb Color, double Opacity)> texts
    ) =>
        Step(ground, end, color =>
            texts.All(text => Between(Over(text.Color, color, text.Opacity), color) >= Text)
        );

    /// <summary>Returns the color of a text on a background: white, or black where white cannot be read.</summary>
    /// <param name="ground">The background.</param>
    public static Rgb On(Rgb ground) => Between(_white, ground) >= Text ? _white : _black;

    private static Rgb Step(Rgb color, Rgb end, Func<Rgb, bool> isEnough)
    {
        for (var step = 0; step < _steps; step++)
        {
            var mixed = Mix(color, end, (double)step / _steps);
            if (isEnough(mixed))
            {
                return mixed;
            }
        }
        return end;
    }

    private static Rgb Mix(Rgb from, Rgb to, double part)
    {
        return new Rgb(
            (Channel(from.R, to.R) << 16) | (Channel(from.G, to.G) << 8) | Channel(from.B, to.B)
        );

        int Channel(byte one, byte other) => (int)Math.Round(one + ((other - one) * part));
    }
}
