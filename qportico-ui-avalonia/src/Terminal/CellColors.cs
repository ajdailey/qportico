using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>The two colors a cell is drawn in.</summary>
/// <param name="Text">The text.</param>
/// <param name="Behind">The background.</param>
internal readonly record struct CellColors(Rgb Text, Rgb Behind)
{
    /// <summary>
    /// The least contrast of text on a background the program chose. The numbered colors are made
    /// for the scheme's background, so two of them together can be close to each other.
    /// </summary>
    internal const double LeastContrast = 3;

    private static readonly Rgb _black = new(0);
    private static readonly Rgb _white = new(0xffffff);

    /// <summary>Returns the colors of a cell.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="frame">The frame it is in.</param>
    /// <param name="look">The colors of selected text.</param>
    /// <param name="cache">Keeps the readable text colors.</param>
    internal static CellColors Of(
        in TerminalCell cell,
        TerminalFrame frame,
        TerminalLook look,
        Dictionary<CellColors, Rgb> cache
    )
    {
        if (cell.Selected)
        {
            return new CellColors(look.SelectionText, look.Selection);
        }
        var colors = new CellColors(cell.Foreground, cell.Background);
        // The same color twice hides text on purpose, as for a password.
        return cell.Background == frame.Background || cell.Foreground == cell.Background
            ? colors
            : colors with
            {
                Text = Readable(colors, cache),
            };
    }

    /// <summary>Returns the color of a cell's underline, for which the rules of its text apply.</summary>
    /// <param name="cell">The cell.</param>
    /// <param name="frame">The frame it is in.</param>
    /// <param name="look">The colors of selected text.</param>
    /// <param name="cache">Keeps the readable text colors.</param>
    internal static Rgb OfLine(
        in TerminalCell cell,
        TerminalFrame frame,
        TerminalLook look,
        Dictionary<CellColors, Rgb> cache
    ) =>
        Of(
            cell with
            {
                Foreground = frame.LineColorOf(cell, cell.Foreground),
            },
            frame,
            look,
            cache
        ).Text;

    private static Rgb Readable(CellColors colors, Dictionary<CellColors, Rgb> cache)
    {
        if (!cache.TryGetValue(colors, out var text))
        {
            if (cache.Count >= 4096)
            {
                cache.Clear();
            }
            text = Readable(colors);
            cache.Add(colors, text);
        }
        return text;
    }

    private static Rgb Readable(CellColors colors)
    {
        if (Contrast.Between(colors.Text, colors.Behind) >= LeastContrast)
        {
            return colors.Text;
        }
        return Contrast.Between(_black, colors.Behind) >= Contrast.Between(_white, colors.Behind)
            ? _black
            : _white;
    }
}
