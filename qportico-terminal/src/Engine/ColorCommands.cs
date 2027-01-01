using System.Buffers.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Sets, reports and resets colors by OSC. A bad part ends a list of numbered colors and is skipped
/// in a list of the others, as in xterm.
/// </summary>
/// <param name="palette">The colors.</param>
/// <param name="modes">Tells whether text and background are swapped.</param>
/// <param name="replies">Answers.</param>
internal sealed class ColorCommands(Palette palette, ModeSet modes, Replies replies)
{
    private const int ForText = 10;
    private const int ForBackground = 11;
    private const int ForCursor = 12;

    /// <summary>Acts on OSC 4: pairs of an index and a color or <c>?</c>.</summary>
    /// <param name="command">The string.</param>
    internal void SetNumbered(SystemCommand command)
    {
        var rest = command.Text;
        for (var pair = 0; pair < Palette.Size; pair++)
        {
            var index = Index(Next(ref rest));
            if (index == null || rest.IsEmpty)
            {
                return;
            }
            var text = Next(ref rest);
            if (text is [(byte)'?'])
            {
                replies.Color(4, index, palette[index.Value], command.Bell);
            }
            else if (ColorSpec.Read(text) is { } color)
            {
                palette[index.Value] = color;
            }
            else
            {
                return;
            }
            if (rest.IsEmpty)
            {
                return;
            }
        }
    }

    /// <summary>Acts on OSC 104: resets the listed colors, or all without a list.</summary>
    /// <param name="command">The string.</param>
    internal void ResetNumbered(SystemCommand command)
    {
        var rest = command.Text;
        if (rest.IsEmpty)
        {
            palette.ResetNumbered();
        }
        while (!rest.IsEmpty)
        {
            var text = Next(ref rest);
            if (text.IsEmpty || Index(text) is not { } index)
            {
                return;
            }
            palette.Reset(index);
        }
    }

    /// <summary>
    /// Acts on OSC 10, 11 and 12: a color or <c>?</c>. Further ones belong to the next numbers.
    /// </summary>
    /// <param name="command">The string.</param>
    internal void SetOther(SystemCommand command)
    {
        var rest = command.Text;
        for (var number = command.Number; number <= ForCursor && !rest.IsEmpty; number++)
        {
            var text = Next(ref rest);
            if (text is [(byte)'?'])
            {
                replies.Color(number, null, Get(number), command.Bell);
            }
            else if (ColorSpec.Read(text) is { } color)
            {
                Set(number, color);
            }
        }
    }

    /// <summary>Acts on OSC 110, 111 and 112, which take no text.</summary>
    /// <param name="command">The string.</param>
    internal void ResetOther(SystemCommand command)
    {
        if (!command.Text.IsEmpty)
        {
            return;
        }
        switch (Shown(command.Number - 100))
        {
            case ForText:
                palette.ResetForeground();
                break;
            case ForBackground:
                palette.ResetBackground();
                break;
            case ForCursor:
                palette.ResetCursor();
                break;
        }
    }

    /// <summary>Reverse mode swaps what the numbers of text and background mean.</summary>
    private int Shown(int number) =>
        number != ForCursor && modes[Mode.Reverse] ? ForText + ForBackground - number : number;

    private Rgb Get(int number) =>
        Shown(number) switch
        {
            ForText => palette.Foreground,
            ForBackground => palette.Background,
            _ => palette.Cursor,
        };

    private void Set(int number, Rgb color)
    {
        switch (Shown(number))
        {
            case ForText:
                palette.Foreground = color;
                break;
            case ForBackground:
                palette.Background = color;
                break;
            default:
                palette.Cursor = color;
                break;
        }
    }

    /// <summary>Takes the part before the next semicolon off a list.</summary>
    private static ReadOnlySpan<byte> Next(ref ReadOnlySpan<byte> rest)
    {
        var end = rest.IndexOf((byte)';');
        var part = end < 0 ? rest : rest[..end];
        rest = end < 0 ? [] : rest[(end + 1)..];
        return part;
    }

    /// <summary>Reads the number of a color; an omitted one is 0.</summary>
    private static int? Index(ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty)
        {
            return 0;
        }
        return
            Utf8Parser.TryParse(text, out uint index, out var read)
            && read == text.Length
            && index < Palette.Size
            ? (int)index
            : null;
    }
}
