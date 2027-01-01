using System.Buffers;
using System.Text;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Text in which a letter and its marks are one character where Unicode has one, so that both forms
/// of an accent are equal. It knows where each character comes from.
/// </summary>
/// <remarks>
/// Not .NET's normalization, which depends on the system's data and does nothing without it. It also
/// composes what NFC leaves apart, such as U+0958: otherwise the letter alone would be found in it,
/// and a repetition in a pattern would only take the mark. Both forms still give the same text.
/// </remarks>
internal sealed class ComposedText
{
    private const int HangulFirst = 0xAC00;
    private const int HangulCount = 11172;
    private const int Leads = 0x1100;
    private const int Vowels = 0x1161;
    private const int Tails = 0x11A7;

    private readonly ArrayBufferWriter<char> _text;
    private readonly List<int> _starts;
    private readonly List<int> _ends;

    private ComposedText(int length) =>
        (_text, _starts, _ends) = (new(length), new(length), new(length));

    /// <summary>The composed characters.</summary>
    internal ReadOnlySpan<char> Text => _text.WrittenSpan;

    /// <summary>
    /// Composes a text. Code units that are half a character stay as they are.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>Null when the text stays as it is.</returns>
    internal static ComposedText? Of(ReadOnlySpan<char> text)
    {
        // No character below the first mark can change.
        var from = text.IndexOfAnyExceptInRange('\0', '\u02FF');
        while (from >= 0 && from < text.Length && !IsChanging(text[from..], out var length))
        {
            from += length;
        }
        if (from < 0 || from == text.Length)
        {
            return null;
        }
        var composed = new ComposedText(text.Length);
        composed.Read(text);
        return composed;
    }

    /// <summary>Composes a text, if that changes it.</summary>
    /// <param name="text">The text.</param>
    internal static string Compose(string text) => Of(text) is { } made ? $"{made.Text}" : text;

    /// <summary>Gives the characters some composed ones come from.</summary>
    /// <param name="composed">The composed characters, at least one.</param>
    internal Range Source(Range composed) =>
        _starts[composed.Start.Value].._ends[composed.End.Value - 1];

    /// <summary>The first composed character that comes from a place or one after it.</summary>
    /// <param name="source">The place.</param>
    internal int IndexOf(int source)
    {
        var (low, high) = (0, _starts.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = _starts[middle] < source ? (middle + 1, high) : (low, middle);
        }
        return low;
    }

    /// <summary>
    /// Tells whether the first character is one that can change alone or with those before it.
    /// </summary>
    private static bool IsChanging(ReadOnlySpan<char> text, out int length) =>
        ComposedTable.ClassOf(Scalar(text, out length)) != 0;

    private static bool IsChangingAt(ReadOnlySpan<char> text, int at) =>
        at < text.Length && IsChanging(text[at..], out _);

    /// <summary>The first character, or the code unit when it is half of one.</summary>
    private static int Scalar(ReadOnlySpan<char> text, out int length) =>
        Rune.DecodeFromUtf16(text, out var rune, out length) == OperationStatus.Done
            ? rune.Value
            : text[0];

    private void Read(ReadOnlySpan<char> text)
    {
        var parts = new List<Part>();
        for (var at = 0; at < text.Length; )
        {
            // One character and those after it that can change it. Most have none.
            var scalar = Scalar(text[at..], out var length);
            var end = at + length;
            if (ComposedTable.ClassOf(scalar) == 0 && !IsChangingAt(text, end))
            {
                Add(new Part(scalar, 0, at, end));
                at = end;
                continue;
            }
            parts.Clear();
            Decompose(parts, scalar, at, end);
            for (; IsChangingAt(text, end); end += length)
            {
                scalar = Scalar(text[end..], out length);
                Decompose(parts, scalar, end, end + length);
            }
            Order(parts);
            Compose(parts);
            foreach (var part in parts)
            {
                Add(part);
            }
            at = end;
        }
    }

    private static void Decompose(List<Part> parts, int scalar, int start, int end)
    {
        if (scalar is >= HangulFirst and < HangulFirst + HangulCount)
        {
            // One without a tail and one with it are both one step from a lead and a vowel.
            var (syllable, tail) = Math.DivRem(scalar - HangulFirst, 28);
            parts.Add(new Part(HangulFirst + syllable * 28, 0, start, end));
            if (tail != 0)
            {
                parts.Add(new Part(Tails + tail, 0, start, end));
            }
        }
        else if (ComposedTable.TryDecompose(scalar, out var first, out var second))
        {
            Decompose(parts, first, start, end);
            if (second != 0)
            {
                Decompose(parts, second, start, end);
            }
        }
        else
        {
            var kind = ComposedTable.ClassOf(scalar);
            parts.Add(new Part(scalar, kind == 255 ? 0 : kind, start, end));
        }
    }

    /// <summary>Sorts the marks between two other characters by their classes.</summary>
    private static void Order(List<Part> parts)
    {
        for (var first = 0; first < parts.Count; first++)
        {
            var end = first;
            var isOrdered = true;
            for (; end < parts.Count && parts[end].Class != 0; end++)
            {
                isOrdered &= end == first || parts[end - 1].Class <= parts[end].Class;
            }
            if (!isOrdered)
            {
                // They share their source, so that places in the text stay in order.
                var (start, last) = (parts[first].Start, parts[end - 1].End);
                Part[] sorted = [.. parts.GetRange(first, end - first).OrderBy(part => part.Class)];
                for (var at = first; at < end; at++)
                {
                    parts[at] = sorted[at - first] with { Start = start, End = last };
                }
            }
            first = end;
        }
    }

    private static void Compose(List<Part> parts)
    {
        var (count, starter) = (0, -1);
        for (var at = 0; at < parts.Count; at++)
        {
            var part = parts[at];
            // A mark is kept from the letter by one of its class before it, any other by all.
            var isFree =
                starter == count - 1
                || count > 0 && part.Class != 0 && parts[count - 1].Class < part.Class;
            if (
                starter >= 0
                && isFree
                && Pair(parts[starter].Scalar, part.Scalar) is > 0 and var whole
            )
            {
                parts[starter] = parts[starter] with { Scalar = whole, End = part.End };
                continue;
            }
            if (part.Class == 0)
            {
                starter = count;
            }
            parts[count++] = part;
        }
        parts.RemoveRange(count, parts.Count - count);
    }

    private static int Pair(int first, int second)
    {
        if (first is >= Leads and < Leads + 19 && second is >= Vowels and < Vowels + 21)
        {
            return HangulFirst + ((first - Leads) * 21 + second - Vowels) * 28;
        }
        var syllable = first - HangulFirst;
        return
            syllable is >= 0 and < HangulCount
            && syllable % 28 == 0
            && second is > Tails and < Tails + 28
            ? first + second - Tails
            : ComposedTable.Compose(first, second);
    }

    private void Add(Part part)
    {
        var length = 1;
        var units = _text.GetSpan(2);
        if (part.Scalar > char.MaxValue)
        {
            length = new Rune(part.Scalar).EncodeToUtf16(units);
        }
        else
        {
            units[0] = (char)part.Scalar;
        }
        _text.Advance(length);
        // A letter can end behind a mark that stayed beside it.
        var end = Math.Max(part.End, _ends.Count == 0 ? 0 : _ends[^1]);
        for (; length > 0; length--)
        {
            _starts.Add(part.Start);
            _ends.Add(end);
        }
    }

    /// <summary>A character and the text it comes from.</summary>
    private readonly record struct Part(int Scalar, int Class, int Start, int End);
}
