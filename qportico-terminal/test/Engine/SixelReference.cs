using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// A second reading of the rules for Sixel data: complete data, patterns, real numbers and one entry
/// for each painted pixel. The limits are written out here.
/// </summary>
internal sealed partial class SixelReference
{
    private static readonly string _start =
        "000000 3333cc cc2121 33cc33 cc33cc 33cccc cccc33 878787 "
        + "424242 545499 994242 549954 995499 549999 999954 cccccc";

    private readonly Dictionary<(int X, int Y), uint> _painted = [];
    private readonly uint[] _registers = new uint[1024];
    private readonly int _mostWidth;
    private int _selected = 3;
    private uint? _background;
    private bool _started;
    private (int Width, int Height) _least;
    private int _x;
    private int _y;

    private SixelReference(int mostWidth)
    {
        _mostWidth = mostWidth;
        var colors = _start.Split(' ').Select(c => Convert.ToUInt32(c, 16)).ToArray();
        colors.CopyTo(_registers, 0);
    }

    /// <summary>Gives the size and pixels, or null when there is no picture.</summary>
    internal static (int Width, int Height, uint[] Pixels)? Decode(
        string data,
        bool fills,
        int mostWidth
    )
    {
        var reference = new SixelReference(mostWidth);
        // C0, DEL and blanks have no effect anywhere.
        var clean = string.Concat(data.Where(c => c is > ' ' and not '\u007F'));
        foreach (Match part in Part().Matches(clean))
        {
            reference.Act(part, fills);
        }
        return reference.Result();
    }

    [GeneratedRegex("([!\"#])([0-9;]*)([?-~]?)|([?-~])|([$-])")]
    private static partial Regex Part();

    private void Act(Match part, bool fills)
    {
        int?[] numbers = [.. part.Groups[2].Value.Split(';').Select(Number)];
        var count = 1;
        switch (part.Groups[1].Value)
        {
            case "!":
                count = numbers is [> 0] ? numbers[0]!.Value : 1;
                break;
            case "\"":
                var (width, height) =
                    numbers.Length > 3 ? (numbers[2] ?? 0, numbers[3] ?? 0) : default;
                if (!_started && width <= 4096 && height <= 4096)
                {
                    _least.Width = Math.Max(_least.Width, Math.Min(width, _mostWidth));
                    _least.Height = Math.Max(_least.Height, height);
                }
                break;
            case "#":
                _selected = Math.Min(numbers[0] ?? 0, 1023);
                _registers[_selected] = Color(numbers) ?? _registers[_selected];
                break;
        }
        switch (part.Groups[5].Value)
        {
            case "$":
                _x = 0;
                break;
            case "-":
                (_x, _y) = (0, _y + 6);
                break;
        }
        var sixel = part.Groups[3].Value + part.Groups[4].Value;
        if (sixel != "")
        {
            Paint(sixel[0] - '?', count, fills);
        }
    }

    private void Paint(int bits, int count, bool fills)
    {
        if (!_started && fills)
        {
            _background = _registers[0];
        }
        _started = true;
        for (var end = Math.Min(_x + count, _mostWidth); _x < end; _x++)
        {
            for (var bit = 0; bit < 6 && _y + bit < 4096; bit++)
            {
                if ((bits >> bit & 1) != 0)
                {
                    _painted[(_x, _y + bit)] = _registers[_selected];
                }
            }
        }
    }

    private (int, int, uint[])? Result()
    {
        var width = _painted.Keys.Select(at => at.X + 1).Append(_least.Width).Max();
        var height = _painted.Keys.Select(at => at.Y + 1).Append(_least.Height).Max();
        if (!_started || width == 0 || height == 0)
        {
            return null;
        }
        var pixels = new uint[width * height];
        if (_background is { } background)
        {
            for (var y = 0; y < _least.Height; y++)
            {
                pixels.AsSpan(y * width, _least.Width).Fill(0xFF000000 | background);
            }
        }
        foreach (var ((x, y), color) in _painted)
        {
            pixels[y * width + x] = 0xFF000000 | color;
        }
        return (width, height, pixels);
    }

    private static uint? Color(int?[] numbers) =>
        numbers switch
        {
            [_, 2, { } red and <= 100, { } green and <= 100, { } blue and <= 100] => Pack(i =>
                (
                    i == 0 ? red
                    : i == 1 ? green
                    : blue,
                    100
                )
            ),
            [_, 1, { } hue and <= 360, { } lightness and <= 100, { } saturation and <= 100] => Pack(
                i => FromHue(i, hue, lightness, saturation)
            ),
            _ => null,
        };

    /// <summary>The usual formula, in which 0 is red, for a hue that starts at blue.</summary>
    /// <returns>A fraction.</returns>
    private static (long, long) FromHue(int part, int hue, int lightness, int saturation)
    {
        var turned =
            (
                (
                    part == 0 ? 0
                    : part == 1 ? 240
                    : 120
                )
                + hue
                + 240
            ) % 360;
        var weight = Math.Clamp(Math.Min(turned - 90, 270 - turned), -30, 30);
        var chroma = (100 - Math.Abs(2 * lightness - 100)) * saturation;
        return (6000 * lightness - chroma * weight, 600_000);
    }

    /// <summary>Takes the high byte of each part as a number of 16 bits.</summary>
    private static uint Pack(Func<int, (long Part, long Whole)> parts) =>
        Enumerable
            .Range(0, 3)
            .Select(parts)
            .Aggregate(0u, (color, p) => color << 8 | (uint)(p.Part * 65535 / p.Whole / 256));

    private static int? Number(string digits) =>
        digits == ""
            ? null
            : (int)BigInteger.Min(65535, BigInteger.Parse(digits, CultureInfo.InvariantCulture));
}
