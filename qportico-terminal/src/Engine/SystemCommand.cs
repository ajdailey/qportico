namespace QPortico.Terminal.Engine;

/// <summary>An OSC string: a number, and the text after the first semicolon.</summary>
internal readonly ref struct SystemCommand
{
    /// <summary>The number of a string that does not start with one. It has no function.</summary>
    internal const int NoNumber = -1;

    private const int LargestNumber = ushort.MaxValue;

    /// <summary>Reads a string.</summary>
    /// <param name="bytes">The bytes, without C0 and DEL.</param>
    /// <param name="bell">True when BEL ended it, not ST.</param>
    /// <param name="hadControls">True when C0 or DEL were removed.</param>
    internal SystemCommand(ReadOnlySpan<byte> bytes, bool bell, bool hadControls)
    {
        var end = bytes.IndexOf((byte)';');
        Number = ReadNumber(end < 0 ? bytes : bytes[..end]);
        Text = Number == NoNumber || end < 0 ? [] : bytes[(end + 1)..];
        Bell = bell;
        HadControls = hadControls;
    }

    /// <summary>The number, 0 when it is omitted as in xterm, or <see cref="NoNumber"/>.</summary>
    internal int Number { get; }

    /// <summary>
    /// The text as received, without C0 and DEL; empty without a number. It can be invalid UTF-8
    /// or hold encoded C1 controls and direction overrides, so remove those after decoding.
    /// </summary>
    internal ReadOnlySpan<byte> Text { get; }

    /// <summary>True when BEL ended the string, not ST. A reply ends the same way.</summary>
    internal bool Bell { get; }

    /// <summary>
    /// True when C0 or DEL were inside. An unterminated link collects later output, line ends
    /// included, so a link (8) must then not act and only ends the link before it.
    /// </summary>
    internal bool HadControls { get; }

    /// <summary>Reads the number of a string whose end is missing.</summary>
    /// <param name="bytes">The start of the string.</param>
    /// <returns>
    /// <see cref="Number"/>; <see cref="NoNumber"/> also without a semicolon, because the missing
    /// part can hold more digits.
    /// </returns>
    internal static int ReadNumberOfCut(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)';');
        return end < 0 ? NoNumber : ReadNumber(bytes[..end]);
    }

    private static int ReadNumber(ReadOnlySpan<byte> digits)
    {
        var number = 0;
        foreach (var value in digits)
        {
            number = number * 10 + value - '0';
            if (value is < (byte)'0' or > (byte)'9' || number > LargestNumber)
            {
                return NoNumber;
            }
        }
        return number;
    }
}
