namespace QPortico.Terminal.Engine;

/// <summary>
/// Reads the data of a Sixel picture, which can be cut anywhere. No data makes it throw. C0, DEL and
/// blanks have no effect, also inside a number; any other character without a function ends one.
/// </summary>
/// <param name="canvas">Takes the pixels.</param>
/// <param name="colors">Takes the colors.</param>
/// <param name="fills">True to fill the size of the picture with register 0.</param>
internal sealed class SixelReader(SixelCanvas canvas, SixelColors colors, bool fills)
{
    /// <summary>Larger numbers become this one.</summary>
    internal const int LargestNumber = ushort.MaxValue;

    /// <summary>What stands for a number that was left out.</summary>
    internal const int Omitted = -1;

    private const byte NoCommand = 0;
    private const byte Repeat = (byte)'!';
    private const byte Size = (byte)'"';
    private const byte Color = (byte)'#';
    private const byte FirstSixel = (byte)'?';
    private const byte LastSixel = (byte)'~';
    private const byte Delete = 0x7F;

    /// <summary>The numbers of the longest command.</summary>
    private readonly int[] _numbers = new int[5];

    /// <summary>The numbers given, at most one more than fit.</summary>
    private int _count;

    /// <summary>The command whose numbers are being read.</summary>
    private byte _command;
    private bool _started;

    /// <summary>Reads the next part of the data.</summary>
    /// <param name="data">The bytes, as received.</param>
    internal void Read(ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            switch (value)
            {
                case >= FirstSixel and <= LastSixel:
                    Paint(value - FirstSixel);
                    break;
                case >= (byte)'0' and <= (byte)'9':
                    Digit(value - '0');
                    break;
                case (byte)';':
                    Separate();
                    break;
                case <= (byte)' ' or Delete:
                    break;
                default:
                    EndCommand();
                    Act(value);
                    break;
            }
        }
    }

    private void Paint(int bits)
    {
        var count = 1;
        if (_command != NoCommand)
        {
            count = _command == Repeat && _count == 1 ? Math.Max(_numbers[0], 1) : 1;
            EndCommand();
        }
        if (!_started)
        {
            _started = true;
            canvas.Start(fills ? colors.NumberOfBackground() : ColorTable.Transparent);
        }
        canvas.Paint(bits, count, bits == 0 ? ColorTable.Transparent : colors.Number());
    }

    private void Act(byte value)
    {
        switch (value)
        {
            case Repeat or Size or Color:
                _command = value;
                _count = 1;
                _numbers[0] = Omitted;
                break;
            case (byte)'$':
                canvas.Return();
                break;
            case (byte)'-':
                canvas.NextBand();
                break;
        }
    }

    private void Digit(int digit)
    {
        if (_command == NoCommand || _count > _numbers.Length)
        {
            return;
        }
        ref var number = ref _numbers[_count - 1];
        number = Math.Min(Math.Max(number, 0) * 10 + digit, LargestNumber);
    }

    private void Separate()
    {
        if (_command == NoCommand || _count > _numbers.Length)
        {
            return;
        }
        if (_count < _numbers.Length)
        {
            _numbers[_count] = Omitted;
        }
        _count++;
    }

    /// <summary>Acts on the numbers. A count that no sixel followed has no effect.</summary>
    private void EndCommand()
    {
        var command = _command;
        _command = NoCommand;
        if (command == Color)
        {
            colors.Select(Math.Max(_numbers[0], 0));
            if (_count == _numbers.Length)
            {
                colors.Set(_numbers[1], _numbers[2], _numbers[3], _numbers[4]);
            }
        }
        else if (command == Size && _count >= 4)
        {
            canvas.SetSize(_numbers[2], _numbers[3]);
        }
    }
}
