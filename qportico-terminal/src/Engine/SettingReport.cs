using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>Gives the settings DECRQSS asks for, in the form of the sequence that sets them.</summary>
internal static class SettingReport
{
    /// <summary>In the order of xterm.</summary>
    private static readonly (uint Bit, int Number)[] _attributes =
    [
        (CellAttributes.Bold, 1),
        (CellAttributes.Underline, 4),
        (CellAttributes.Blink, 5),
        (CellAttributes.Inverse, 7),
        (CellAttributes.Hidden, 8),
        (CellAttributes.Dim, 2),
        (CellAttributes.Italic, 3),
        (CellAttributes.Strikethrough, 9),
        (CellAttributes.DoubleUnderline, 21),
        (CellAttributes.Overline, 53),
    ];

    /// <summary>Gives a setting.</summary>
    /// <param name="name">What the program asked for: the end of the sequence that sets it.</param>
    /// <param name="screen">The screen.</param>
    /// <param name="modes">The modes.</param>
    /// <returns>The value and the name, or null for a setting not known.</returns>
    internal static string? Read(ReadOnlySpan<byte> name, Screen screen, ModeSet modes)
    {
        var margins = screen.Margins;
        return name switch
        {
            [(byte)'m'] => Style(screen.Style),
            [(byte)'r'] => $"{margins.Top + 1};{margins.Bottom + 1}r",
            [(byte)'s'] => $"{margins.Left + 1};{margins.Right + 1}s",
            [(byte)'t'] => $"{screen.Lines}t",
            [(byte)' ', (byte)'q'] => $"{Cursor(modes)} q",
            // Level 4 with 7-bit answers.
            [(byte)'"', (byte)'p'] => "64;1\"p",
            _ => null,
        };
    }

    private static int Cursor(ModeSet modes)
    {
        var steady = modes.Shape switch
        {
            CursorShape.Underline => 4,
            CursorShape.Bar => 6,
            _ => 2,
        };
        return modes[Mode.CursorBlinks] ? steady - 1 : steady;
    }

    /// <summary>Gives the style of new text as the sequence that sets it, from the default one.</summary>
    /// <param name="style">The style.</param>
    internal static string Style(CellStyle style)
    {
        var text = new StringBuilder("0");
        foreach (var (bit, number) in _attributes)
        {
            if ((style.Attributes & bit) != 0)
            {
                text.Append(CultureInfo.InvariantCulture, $";{number}");
                var shape = (style.Attributes & CellAttributes.Shape) >> CellAttributes.ShapeShift;
                if (bit == CellAttributes.Underline && shape != 0)
                {
                    text.Append(CultureInfo.InvariantCulture, $":{shape + 2}");
                }
            }
        }
        Add(text, style.Foreground, 30);
        Add(text, style.Background, 40);
        Add(text, style.Line, 50);
        return text.Append('m').ToString();
    }

    private static void Add(StringBuilder text, uint color, int first)
    {
        var (index, value) = (CellColor.IndexOf(color), CellColor.ValueOf(color));
        if (index is { } number)
        {
            text.Append(
                number switch
                {
                    < 8 when first < 50 => $";{first + number}",
                    < 16 when first < 50 => $";{first + 60 + number - 8}",
                    _ => $";{first + 8}:5:{number}",
                }
            );
        }
        else if (value is { } rgb)
        {
            var parts = new Rgb(rgb);
            text.Append(
                CultureInfo.InvariantCulture,
                $";{first + 8}:2::{parts.R}:{parts.G}:{parts.B}"
            );
        }
    }
}
