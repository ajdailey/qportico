using System.Collections.Immutable;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>Collects the colors of the underlines of one frame, so that a cell needs only a number.</summary>
internal sealed class FrameColors
{
    /// <summary>The most colors of a frame. A cell after that has the color of its text.</summary>
    internal const int Most = ushort.MaxValue;

    private readonly Dictionary<int, ushort> _numbers = [];
    private ImmutableArray<Rgb>.Builder? _colors;

    /// <summary>Gives the frame's number for a color, or 0 when the frame has no room.</summary>
    /// <param name="color">The color.</param>
    internal ushort Number(Rgb color)
    {
        if (!_numbers.TryGetValue(color.Value, out var number) && _numbers.Count < Most)
        {
            _colors ??= ImmutableArray.CreateBuilder<Rgb>();
            _colors.Add(color);
            number = (ushort)_colors.Count;
            _numbers.Add(color.Value, number);
        }
        return number;
    }

    /// <summary>Gives the colors in the order of their numbers and starts another frame.</summary>
    internal ImmutableArray<Rgb> Take()
    {
        if (_colors is not { } colors)
        {
            return [];
        }
        _colors = null;
        _numbers.Clear();
        return colors.DrainToImmutable();
    }
}
