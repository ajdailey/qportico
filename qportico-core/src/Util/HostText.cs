using System.Globalization;
using System.Text;

namespace QPortico.Core.Util;

/// <summary>How <see cref="HostText.Clean"/> treats a text.</summary>
/// <param name="Length">The most UTF-16 units to keep.</param>
/// <param name="Lines">True to keep line ends; a Windows one becomes a plain one.</param>
/// <param name="Replacement">
/// Takes the place of each unsafe character, for a log or a protocol. Tabs stay together with
/// line ends, and a cut leaves no mark. Null makes a text for a window: unsafe characters go, a tab
/// becomes a blank, blanks at the ends and runs of blank lines go, and <c>...</c> follows a cut.
/// </param>
public readonly record struct HostTextOptions(
    int Length,
    bool Lines = false,
    char? Replacement = null
);

/// <summary>
/// Makes text from a host safe outside the terminal. Unsafe are control and format characters, the
/// ones that change text direction among them, line and paragraph separators, unpaired surrogates,
/// U+FFFD, letters and marks that show nothing, and characters without a meaning in Unicode. The joiners
/// U+200C and U+200D, which some scripts and emoji use, are no exception: two names could differ in them
/// alone, and without them a text still reads.
/// </summary>
public static class HostText
{
    /// <summary>Cleans a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="options">What stays.</param>
    public static string Clean(string text, HostTextOptions options) =>
        options.Replacement is { } replacement
            ? Replace(text, options, replacement)
            : Tidy(text, options);

    /// <summary>Cleans a text for a line of the log: <c>_</c> for an unsafe character, and <c>...</c> after a cut.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">The most UTF-16 units to keep of it.</param>
    public static string Line(string text, int length)
    {
        // Each character gives as many units as it has, or one.
        var clean = Clean(text, new(int.MaxValue, Replacement: '_'));
        return clean.Length <= length ? clean : Clean(clean, new(length, Replacement: '_')) + "...";
    }

    /// <summary>
    /// Puts a cleaned text in quotation marks, with a backslash before each one inside, so that it cannot end
    /// before its end.
    /// </summary>
    public static string Quote(string clean) =>
        '"'
        + clean
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
        + '"';

    /// <summary>
    /// Makes a text safe for a window without leaving anything out: what <see cref="Clean"/> would take away, each blank
    /// but the plain one and each letter that reads from right to left show as their numbers, such as
    /// <c>&lt;U+202E&gt;</c>.
    /// </summary>
    public static string Reveal(string text)
    {
        var shown = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            var isPlain =
                IsSafe(rune, lines: false)
                && !ReadsFromRight(rune.Value)
                && (rune.Value == ' ' || !Rune.IsWhiteSpace(rune));
            shown.Append(isPlain ? rune.ToString() : $"<U+{rune.Value:X4}>");
        }
        return shown.ToString();
    }

    /// <summary>The blocks Unicode keeps for scripts from right to left. Such a letter can turn what is next to it.</summary>
    private static bool ReadsFromRight(int character) =>
        character
            is (>= 0x0590 and <= 0x08FF)
                or (>= 0xFB1D and <= 0xFDFF)
                or (>= 0xFE70 and <= 0xFEFF)
                or (>= 0x10800 and <= 0x10FFF)
                or (>= 0x1E800 and <= 0x1EFFF);

    private static string Replace(string text, HostTextOptions options, char replacement)
    {
        var clean = new StringBuilder(Math.Min(text.Length, options.Length));
        var safe = options.Lines ? text.ReplaceLineEnds() : text;
        foreach (var rune in safe.EnumerateRunes())
        {
            var stays =
                IsSafe(rune, options.Lines) || (options.Lines && rune.Value is '\n' or '\t');
            if (clean.Length + (stays ? rune.Utf16SequenceLength : 1) > options.Length)
            {
                break;
            }
            if (stays)
            {
                clean.Append(rune.ToString());
            }
            else
            {
                clean.Append(replacement);
            }
        }
        return clean.ToString();
    }

    private static string Tidy(string text, HostTextOptions options)
    {
        var clean = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n' && options.Lines)
            {
                TrimBlanks(clean);
                if (clean.Length > 0 && !EndsWithBlankLine(clean))
                {
                    clean.Append('\n');
                }
            }
            else if (rune.Value is '\n' or '\t')
            {
                clean.Append(' ');
            }
            else if (IsSafe(rune, options.Lines))
            {
                clean.Append(rune.ToString());
            }
            if (clean.Length > options.Length)
            {
                clean.Length = char.IsHighSurrogate(clean[options.Length - 1])
                    ? options.Length - 1
                    : options.Length;
                return clean.ToString().Trim() + "...";
            }
        }
        return clean.ToString().Trim();
    }

    private static string ReplaceLineEnds(this string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static bool IsSafe(Rune rune, bool lines) =>
        rune != Rune.ReplacementChar
        && !ShowsNothing(rune.Value)
        && (lines || !SelectsForm(rune.Value))
        && Rune.GetUnicodeCategory(rune)
            is not (
                UnicodeCategory.Control
                or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned
            );

    /// <summary>
    /// Finds what looks like a blank or like nothing, though Unicode counts it as a letter, a mark
    /// or a symbol. It could push the rest of a text out of sight.
    /// </summary>
    private static bool ShowsNothing(int character) =>
        character
            is 0x034F // Combining grapheme joiner.
                or 0x115F
                or 0x1160
                or 0x3164
                or 0xFFA0 // Hangul fillers.
                or 0x17B4
                or 0x17B5 // Khmer inherent vowels.
                or 0x2800; // Braille pattern without dots.

    /// <summary>
    /// Finds the characters that choose the form of the one before. Two names could differ in them
    /// alone, so only text of several lines keeps them.
    /// </summary>
    private static bool SelectsForm(int character) =>
        character
            is (>= 0xFE00 and <= 0xFE0F)
                or (>= 0xE0100 and <= 0xE01EF)
                or (>= 0x180B and <= 0x180D)
                or 0x180F; // Mongolian.

    private static void TrimBlanks(StringBuilder text)
    {
        while (text.Length > 0 && text[^1] == ' ')
        {
            text.Length--;
        }
    }

    private static bool EndsWithBlankLine(StringBuilder text) =>
        text.Length > 1 && text[^1] == '\n' && text[^2] == '\n';
}
