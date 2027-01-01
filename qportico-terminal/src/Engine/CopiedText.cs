using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Puts the text of a copy together. The blanks at the end of a line are counted and left out, so
/// each character is looked at once: a program can print a line of blanks that fills the scrollback.
/// </summary>
internal sealed class CopiedText
{
    private readonly StringBuilder _text = new();

    /// <summary>The blanks since the last other character of the line.</summary>
    private int _blanks;

    /// <summary>The characters looked at.</summary>
    internal long Looked { get; private set; }

    /// <summary>The characters there is room for.</summary>
    internal int Capacity => _text.Capacity;

    /// <summary>Adds text to the line.</summary>
    /// <param name="part">The text, without line ends.</param>
    internal void Append(ReadOnlySpan<char> part)
    {
        Looked += part.Length;
        var end = part.LastIndexOfAnyExcept(' ') + 1;
        if (end > 0)
        {
            _text.Append(' ', _blanks).Append(part[..end]);
            _blanks = 0;
        }
        _blanks += part.Length - end;
    }

    /// <summary>Ends the line.</summary>
    /// <param name="isLast">True when no other one follows.</param>
    internal void EndLine(bool isLast)
    {
        _blanks = 0;
        if (!isLast)
        {
            _text.Append('\n');
        }
    }

    /// <inheritdoc/>
    public override string ToString() => _text.ToString();
}
