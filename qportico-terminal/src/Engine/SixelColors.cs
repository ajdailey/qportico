namespace QPortico.Terminal.Engine;

/// <summary>
/// The color registers of one picture, and the table of the colors it paints with. A pixel holds a
/// number in this table, so setting a register changes only what is painted later.
/// </summary>
internal sealed class SixelColors
{
    private const int Registers = 1024;
    private const int StartingRegister = 3;
    private const uint Opaque = 0xFF00_0000;

    /// <summary>The registers from 0 up as xterm sets them; the others are black.</summary>
    private static readonly uint[] _starting =
    [
        0x000000,
        0x3333CC,
        0xCC2121,
        0x33CC33,
        0xCC33CC,
        0x33CCCC,
        0xCCCC33,
        0x878787,
        0x424242,
        0x545499,
        0x994242,
        0x549954,
        0x995499,
        0x549999,
        0x999954,
        0xCCCCCC,
    ];

    private readonly uint[] _registers = new uint[Registers];

    /// <summary>
    /// The number of each register's color, or <see cref="ColorTable.Transparent"/> until it paints. Choosing a
    /// register again therefore needs no search.
    /// </summary>
    private readonly ushort[] _numbers = new ushort[Registers];
    private int _selected = StartingRegister;
    private ushort _last;

    /// <summary>Sets the registers to their starting colors.</summary>
    internal SixelColors()
    {
        _starting.CopyTo(_registers, 0);
    }

    /// <summary>Selects the register that paints.</summary>
    /// <param name="register">The register; one past the last acts as the last.</param>
    internal void Select(int register) => _selected = Math.Min(register, Registers - 1);

    /// <summary>
    /// Sets the color of the selected register, which keeps the one it has when a value is out of
    /// range or was left out.
    /// </summary>
    /// <param name="kind">1 for hue, lightness and saturation, 2 for red, green and blue.</param>
    /// <param name="first">The hue in degrees, or red.</param>
    /// <param name="second">The lightness or green, in percent.</param>
    /// <param name="third">The saturation or blue, in percent.</param>
    internal void Set(int kind, int first, int second, int third)
    {
        if (second is < 0 or > 100 || third is < 0 or > 100)
        {
            return;
        }
        switch (kind)
        {
            case 1 when first is >= 0 and <= 360:
                _registers[_selected] = FromHue(first, second, third);
                break;
            case 2 when first is >= 0 and <= 100:
                _registers[_selected] = Rgb(first, second, third, 100);
                break;
            default:
                return;
        }
        _numbers[_selected] = ColorTable.Transparent;
    }

    /// <summary>The number to paint with.</summary>
    internal ushort Number() => _last = NumberOf(_selected);

    /// <summary>The number of register 0, which fills the picture.</summary>
    internal ushort NumberOfBackground() => _last = NumberOf(0);

    /// <summary>The colors painted with so far.</summary>
    internal ColorTable Table { get; } = new();

    private ushort NumberOf(int register)
    {
        ref var number = ref _numbers[register];
        if (number == ColorTable.Transparent)
        {
            number = Table.Find(_registers[register] | Opaque);
            if (number == ColorTable.Transparent)
            {
                // The table is full: the color before paints.
                number = _last;
            }
        }
        return number;
    }

    /// <summary>
    /// Hue 0 is blue, 120 red and 240 green. The parts are fractions of <c>Whole</c>, which makes all of
    /// them exact.
    /// </summary>
    private static uint FromHue(int hue, int lightness, int saturation)
    {
        // 100 for each of two percentages, 2 for the half and 60 for the hue.
        const int Whole = 1_200_000;
        var half = (100 - Math.Abs(2 * lightness - 100)) * saturation * 60;
        var most = 12_000 * lightness + half;
        var least = 12_000 * lightness - half;
        var step = 2 * half / 60 * (hue % 60);
        return (hue / 60 % 6) switch
        {
            0 => Rgb(least + step, least, most, Whole),
            1 => Rgb(most, least, most - step, Whole),
            2 => Rgb(most, least + step, least, Whole),
            3 => Rgb(most - step, most, least, Whole),
            4 => Rgb(least, most, least + step, Whole),
            _ => Rgb(least, most - step, most, Whole),
        };
    }

    private static uint Rgb(int red, int green, int blue, int whole) =>
        Byte(red, whole) << 16 | Byte(green, whole) << 8 | Byte(blue, whole);

    /// <summary>Scales to 16 bits and keeps the high byte, as xterm does.</summary>
    private static uint Byte(int part, int whole) => (uint)(part * 65_535L / whole) >> 8;
}
