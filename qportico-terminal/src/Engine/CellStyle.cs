namespace QPortico.Terminal.Engine;

/// <summary>
/// The look and the link of a cell. A color is a kind in bits 24 and 25 and a value below; 0 is the
/// default color.
/// </summary>
/// <remarks>
/// It must stay four words without a gap: rows compare and store them as such. So the 26 bits of the underline's
/// color are where the others leave room: 20 above the attributes and 6 above the text color.
/// </remarks>
internal readonly record struct CellStyle
{
    private const int LineInAttributes = 12;
    private const int LineInForeground = 26;
    private const int LineBits = 32 - LineInAttributes;
    private const uint AttributeBits = (1u << LineInAttributes) - 1;
    private const uint ColorBits = (1u << LineInForeground) - 1;

    private readonly uint _foreground;
    private readonly uint _background;
    private readonly uint _attributes;
    private readonly uint _link;

    /// <summary>Creates a style.</summary>
    /// <param name="foreground">The text color.</param>
    /// <param name="background">The background color.</param>
    /// <param name="attributes">Bold and the like, one bit each.</param>
    /// <param name="link">The number of the link; 0 is none.</param>
    internal CellStyle(uint foreground, uint background, uint attributes, uint link) =>
        (_foreground, _background, _attributes, _link) = (foreground, background, attributes, link);

    /// <summary>The text color.</summary>
    internal uint Foreground
    {
        get => _foreground & ColorBits;
        init => _foreground = _foreground & ~ColorBits | value;
    }

    /// <summary>The background color.</summary>
    internal uint Background
    {
        get => _background;
        init => _background = value;
    }

    /// <summary>Bold and the like, one bit each.</summary>
    internal uint Attributes
    {
        get => _attributes & AttributeBits;
        init => _attributes = _attributes & ~AttributeBits | value;
    }

    /// <summary>The number of the link; 0 is none.</summary>
    internal uint Link
    {
        get => _link;
        init => _link = value;
    }

    /// <summary>The color of the underline; 0 is that of the text.</summary>
    internal uint Line
    {
        get => _attributes >> LineInAttributes | (_foreground >> LineInForeground) << LineBits;
        init
        {
            _attributes = _attributes & AttributeBits | value << LineInAttributes;
            _foreground = _foreground & ColorBits | (value >> LineBits) << LineInForeground;
        }
    }

    /// <summary>True for a cell without any style.</summary>
    internal bool IsDefault => (_foreground | _background | _attributes | _link) == 0;

    /// <summary>Compares without a copy; a frame asks for each cell.</summary>
    /// <param name="other">The other style.</param>
    internal bool IsSame(in CellStyle other) =>
        (
            (_foreground ^ other._foreground)
            | (_background ^ other._background)
            | (_attributes ^ other._attributes)
            | (_link ^ other._link)
        ) == 0;

    /// <summary>The style of a cell whose text is gone and whose background still shows.</summary>
    internal CellStyle WithoutText =>
        (_attributes & CellAttributes.Inverse) == 0
            ? Erased
            : new(Foreground, _background, CellAttributes.Inverse, 0);

    /// <summary>The style of a cell that is erased or scrolled in: the background only.</summary>
    internal CellStyle Erased => new(0, _background, 0, 0);

    /// <summary>Reads what <see cref="Store"/> wrote.</summary>
    /// <param name="words">At least four words.</param>
    internal static CellStyle Load(ReadOnlySpan<uint> words) =>
        new(words[0], words[1], words[2], words[3]);

    /// <summary>Writes the style as four words.</summary>
    /// <param name="words">Receives them.</param>
    internal void Store(Span<uint> words)
    {
        words[3] = _link;
        words[2] = _attributes;
        words[1] = _background;
        words[0] = _foreground;
    }
}
