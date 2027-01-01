using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Reads the color of an OSC: <c>rgb:</c> with three parts of 1 to 4 hexadecimal digits, or
/// <c>#</c> with 3, 6, 9 or 12 digits. A part is scaled in the first form and filled with zeros in
/// the second, as in xterm. Color names and other forms are not read.
/// </summary>
internal static class ColorSpec
{
    private const int MostDigits = 4;

    /// <summary>Reads a color.</summary>
    /// <param name="text">The text, as received.</param>
    /// <returns>The color, or null.</returns>
    internal static Rgb? Read(ReadOnlySpan<byte> text)
    {
        if (text is [(byte)'#', .. var digits])
        {
            var length = digits.Length / 3;
            return digits.Length % 3 == 0 && length is >= 1 and <= MostDigits
                ? Join(
                    Fill(digits[..length]),
                    Fill(digits[length..(2 * length)]),
                    Fill(digits[(2 * length)..])
                )
                : null;
        }
        if (text.Length < 4 || !Ascii.EqualsIgnoreCase(text[..4], "rgb:"u8))
        {
            return null;
        }
        text = text[4..];
        var first = text.IndexOf((byte)'/');
        var last = text.LastIndexOf((byte)'/');
        // A further separator is in the middle part, which then is no number.
        return first == last
            ? null
            : Join(Scale(text[..first]), Scale(text[(first + 1)..last]), Scale(text[(last + 1)..]));
    }

    private static Rgb? Join(int? red, int? green, int? blue) =>
        red is { } r && green is { } g && blue is { } b ? new Rgb(r << 16 | g << 8 | b) : null;

    /// <summary>The upper 8 of 16 bits, so that <c>f</c> is the brightest.</summary>
    private static int? Scale(ReadOnlySpan<byte> digits) =>
        Number(digits) is { } number
            ? (int)((uint)number * 0xFFFF / ((1u << 4 * digits.Length) - 1) >> 8)
            : null;

    /// <summary>The upper 8 of 16 bits, with the digits first.</summary>
    private static int? Fill(ReadOnlySpan<byte> digits) =>
        Number(digits) is { } number ? number << 4 * (MostDigits - digits.Length) >> 8 : null;

    private static int? Number(ReadOnlySpan<byte> digits)
    {
        if (digits.Length is 0 or > MostDigits)
        {
            return null;
        }
        return int.TryParse(
            digits,
            NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture,
            out var number
        )
            ? number
            : null;
    }
}
