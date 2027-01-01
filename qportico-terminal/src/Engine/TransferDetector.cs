using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Recognizes the hexadecimal header a ZMODEM program sends first and repeats while it waits:
/// <c>**</c>, CAN, <c>B</c>, a type, four flags and a checksum. It only looks at the output, so the
/// header also shows as text. X- and YMODEM have no start that differs from text.
/// </summary>
internal sealed class TransferDetector
{
    private const byte Cancel = 0x18;
    private const byte Return = (byte)'\r';

    /// <summary>The length of <c>**</c> and CAN.</summary>
    private const int Start = 3;

    /// <summary>The digits of the type, the flags and the checksum.</summary>
    private const int Digits = 14;

    /// <summary>The type of a program that wants to send files.</summary>
    private const byte RequestToSend = 0;

    /// <summary>The type of a program that is ready to receive files.</summary>
    private const byte ReadyToReceive = 1;

    private readonly byte[] _digits = new byte[Digits];

    /// <summary>The bytes of the header so far.</summary>
    private int _length;

    /// <summary>What a header announced, until <see cref="Take"/>.</summary>
    internal TransferDirection? Found { get; private set; }

    /// <summary>Returns what was found once, or null.</summary>
    internal TransferDirection? Take()
    {
        var found = Found;
        Found = null;
        return found;
    }

    /// <summary>Ends a header, because something came that is not part of one.</summary>
    internal void Interrupt() => _length = 0;

    /// <summary>Looks at text.</summary>
    /// <param name="text">The text, at least one byte.</param>
    internal void Print(ReadOnlySpan<byte> text)
    {
        if (_length >= Start)
        {
            text = text[Collect(text)..];
            if (text.IsEmpty)
            {
                return;
            }
            Interrupt();
        }
        // Only the asterisks at the end can begin a header.
        _length = text switch
        {
            [.., (byte)'*', (byte)'*'] => 2,
            [(byte)'*'] => Math.Min(_length + 1, 2),
            [.., (byte)'*'] => 1,
            _ => 0,
        };
    }

    /// <summary>Looks at a control.</summary>
    /// <param name="control">The control.</param>
    internal void Execute(byte control)
    {
        if (control == Cancel && _length == 2)
        {
            _length = Start;
            return;
        }
        if (control == Return && _length == Start + 1 + Digits)
        {
            Found = Read();
        }
        Interrupt();
    }

    /// <summary>Takes the <c>B</c> and the digits after CAN.</summary>
    /// <returns>The number of bytes that belong to the header.</returns>
    private int Collect(ReadOnlySpan<byte> text)
    {
        var read = 0;
        for (; read < text.Length; read++, _length++)
        {
            var value = text[read];
            var digit = _length - Start - 1;
            if (digit < 0 ? value != 'B' : digit == Digits || !char.IsAsciiHexDigit((char)value))
            {
                break;
            }
            if (digit >= 0)
            {
                _digits[digit] = value;
            }
        }
        return read;
    }

    private TransferDirection? Read()
    {
        Span<byte> header = stackalloc byte[Digits / 2];
        Convert.FromHexString(_digits, header, out _, out _);
        if (Checksum(header) != 0)
        {
            return null;
        }
        return header[0] switch
        {
            RequestToSend => TransferDirection.FromHost,
            ReadyToReceive => TransferDirection.ToHost,
            _ => null,
        };
    }

    /// <summary>
    /// CRC-16 with the polynomial 0x1021 and a start of 0. Over a header with its own checksum it
    /// is 0.
    /// </summary>
    private static int Checksum(ReadOnlySpan<byte> header)
    {
        var checksum = 0;
        foreach (var value in header)
        {
            checksum ^= value << 8;
            for (var bit = 0; bit < 8; bit++)
            {
                checksum = (checksum & 0x8000) != 0 ? checksum << 1 ^ 0x1021 : checksum << 1;
            }
            checksum &= 0xFFFF;
        }
        return checksum;
    }
}
