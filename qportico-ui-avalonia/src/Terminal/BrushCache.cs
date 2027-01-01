using Avalonia.Media;
using Avalonia.Media.Immutable;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Terminal;

/// <summary>A brush for each color in use. For the UI thread.</summary>
/// <param name="opacity">How much each brush covers, 0 to 1.</param>
internal sealed class BrushCache(double opacity = 1)
{
    /// <summary>A program can use any number of colors, so the cache starts over here.</summary>
    private const int _largest = 4096;

    private readonly Dictionary<Rgb, ImmutableSolidColorBrush> _brushes = [];

    /// <summary>Returns the brush of a color.</summary>
    /// <param name="color">The color.</param>
    internal ImmutableSolidColorBrush Get(Rgb color)
    {
        if (!_brushes.TryGetValue(color, out var brush))
        {
            if (_brushes.Count >= _largest)
            {
                _brushes.Clear();
            }
            brush = new ImmutableSolidColorBrush(Color.FromRgb(color.R, color.G, color.B), opacity);
            _brushes.Add(color, brush);
        }
        return brush;
    }
}
