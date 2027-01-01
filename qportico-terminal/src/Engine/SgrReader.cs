namespace QPortico.Terminal.Engine;

/// <summary>
/// Applies the values of <c>CSI m</c> to a style. A parameter with subparameters has one meaning or
/// none. The exception is a color that began with a semicolon: it takes its values one by one,
/// whatever separates them, and what is left of a parameter then counts as single values. That is
/// what xterm does.
/// </summary>
internal ref struct SgrReader
{
    private const int Underline = 4;
    private const int LargestPart = 255;

    private readonly ReadOnlySpan<ushort> _values;
    private readonly ReadOnlySpan<ushort> _starts;
    private CellStyle _style;

    /// <summary>The next value.</summary>
    private int _at;

    /// <summary>The number of parameters that start at or before <see cref="_at"/>.</summary>
    private int _begun;

    private SgrReader(CellStyle style, Parameters parameters)
    {
        _style = style;
        _values = parameters.Values;
        _starts = parameters.Starts;
    }

    /// <summary>Gives the style after a sequence. The link stays.</summary>
    /// <param name="style">The style before it.</param>
    /// <param name="parameters">The parameters; none means 0.</param>
    internal static CellStyle Apply(CellStyle style, Parameters parameters)
    {
        if (parameters.Count == 0)
        {
            return Plain(style);
        }
        var reader = new SgrReader(style, parameters);
        while (reader._at < reader._values.Length)
        {
            reader.ReadNext();
        }
        return reader._style;
    }

    private static CellStyle Plain(CellStyle style) =>
        default(CellStyle) with
        {
            Link = style.Link,
        };

    /// <summary>The end of the parameter that holds the next value.</summary>
    private int End()
    {
        while (_begun < _starts.Length && _starts[_begun] <= _at)
        {
            _begun++;
        }
        return _begun < _starts.Length ? _starts[_begun] : _values.Length;
    }

    private void ReadNext()
    {
        var end = End();
        var value = _values[_at];
        var isGroup = _starts[_begun - 1] == _at && end - _at > 1;
        if (value is 38 or 48 or 58)
        {
            var color = isGroup ? ColorIn(_values[(_at + 1)..end]) : null;
            _at = isGroup ? end : _at + 1;
            Set(value, isGroup ? color : NextColor());
        }
        else if (isGroup)
        {
            if (value == Underline)
            {
                SetUnderline(_values[_at + 1]);
            }
            _at = end;
        }
        else
        {
            _at++;
            Set(value);
        }
    }

    /// <summary>
    /// Reads a color whose values are separated by colons: a kind and an index, or a kind, a color
    /// space that is ignored and can be left out, and three parts.
    /// </summary>
    private static uint? ColorIn(ReadOnlySpan<ushort> values) =>
        values switch
        {
            [5, var index, ..] => Color(5, [index]),
            [2, var red, var green, var blue] => Color(2, [red, green, blue]),
            [2, _, var red, var green, var blue, ..] => Color(2, [red, green, blue]),
            _ => null,
        };

    /// <summary>
    /// Reads a color after a semicolon. A kind with subparameters has all its values there.
    /// </summary>
    private uint? NextColor()
    {
        if (_at == _values.Length)
        {
            return null;
        }
        var end = End();
        var isGroup = end - _at > 1;
        var kind = _values[_at];
        var count = kind switch
        {
            5 => 1,
            2 => 3,
            _ => 0,
        };
        if (count == 0)
        {
            _at = end;
            return null;
        }
        _at++;
        Span<ushort> parts = stackalloc ushort[count];
        var given = _values[_at..(isGroup ? end : _values.Length)];
        var read = Math.Min(count, given.Length);
        given[..read].CopyTo(parts);
        parts[read..].Clear();
        _at += read;
        return isGroup && read < count ? null : Color(kind, parts);
    }

    /// <summary>Gives a color, or null when a part is too large.</summary>
    private static uint? Color(int kind, ReadOnlySpan<ushort> parts)
    {
        if (parts.ContainsAnyExceptInRange((ushort)0, (ushort)LargestPart))
        {
            return null;
        }
        return kind == 5
            ? CellColor.Indexed(parts[0])
            : CellColor.Direct(parts[0], parts[1], parts[2]);
    }

    /// <summary>Sets the color of the text (38), the background (48) or the underline (58).</summary>
    private void Set(int target, uint? color)
    {
        if (color is { } value)
        {
            _style = target switch
            {
                38 => _style with { Foreground = value },
                48 => _style with { Background = value },
                _ => _style with { Line = value },
            };
        }
    }

    /// <summary>Sets the one shape of the underline. Only 4 and 21 without a shape add to each other.</summary>
    private void SetUnderline(int shape)
    {
        if (shape <= 5)
        {
            Change(
                CellAttributes.AnyUnderline,
                shape switch
                {
                    0 => 0,
                    1 => CellAttributes.Underline,
                    2 => CellAttributes.DoubleUnderline,
                    _ => CellAttributes.Underline | (uint)(shape - 2) << CellAttributes.ShapeShift,
                }
            );
        }
    }

    private void Set(int value)
    {
        switch (value)
        {
            case 0:
                _style = Plain(_style);
                break;
            case 1:
                Change(0, CellAttributes.Bold);
                break;
            case 2:
                Change(0, CellAttributes.Dim);
                break;
            case 3:
                Change(0, CellAttributes.Italic);
                break;
            case Underline:
                Change(CellAttributes.Shape, CellAttributes.Underline);
                break;
            case 5 or 6:
                Change(0, CellAttributes.Blink);
                break;
            case 7:
                Change(0, CellAttributes.Inverse);
                break;
            case 8:
                Change(0, CellAttributes.Hidden);
                break;
            case 9:
                Change(0, CellAttributes.Strikethrough);
                break;
            case 21:
                Change(0, CellAttributes.DoubleUnderline);
                break;
            case 22:
                Change(CellAttributes.Bold | CellAttributes.Dim, 0);
                break;
            case 23:
                Change(CellAttributes.Italic, 0);
                break;
            case 24:
                Change(CellAttributes.AnyUnderline, 0);
                break;
            case 25:
                Change(CellAttributes.Blink, 0);
                break;
            case 27:
                Change(CellAttributes.Inverse, 0);
                break;
            case 28:
                Change(CellAttributes.Hidden, 0);
                break;
            case 29:
                Change(CellAttributes.Strikethrough, 0);
                break;
            case 53:
                Change(0, CellAttributes.Overline);
                break;
            case 55:
                Change(CellAttributes.Overline, 0);
                break;
            case >= 30 and <= 37:
                Set(38, CellColor.Indexed(value - 30));
                break;
            case 39:
                _style = _style with { Foreground = 0 };
                break;
            case >= 40 and <= 47:
                Set(48, CellColor.Indexed(value - 40));
                break;
            case 49:
                _style = _style with { Background = 0 };
                break;
            case 59:
                _style = _style with { Line = 0 };
                break;
            case >= 90 and <= 97:
                Set(38, CellColor.Indexed(value - 90 + 8));
                break;
            case >= 100 and <= 107:
                Set(48, CellColor.Indexed(value - 100 + 8));
                break;
        }
    }

    private void Change(uint ended, uint begun) =>
        _style = _style with { Attributes = _style.Attributes & ~ended | begun };
}
