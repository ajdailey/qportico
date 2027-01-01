using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace QPortico.Core.Terminal;

/// <summary>
/// The characters that belong to a word besides letters, digits and vowel signs, as the user chose
/// them.
/// </summary>
public sealed record WordCharacters
{
    /// <summary>The most UTF-16 units of <see cref="Text"/>.</summary>
    public const int MostText = 256;

    /// <summary>Those of paths and web addresses.</summary>
    public static readonly WordCharacters Standard = new("_-./~@%+#=&?\\:");

    private WordCharacters(string text) => Text = text;

    /// <summary>The characters.</summary>
    public string Text { get; }

    /// <summary>
    /// Checks a set. Blanks, controls, format characters, combining marks and unpaired surrogates are
    /// refused: none of them stands in a cell alone.
    /// </summary>
    /// <param name="text">The characters, in any order; empty for letters and digits only.</param>
    /// <param name="words">The set, or null when refused.</param>
    public static bool TryCreate(string text, [NotNullWhen(true)] out WordCharacters? words)
    {
        words = text.Length <= MostText && AreVisible(text) ? new WordCharacters(text) : null;
        return words != null;
    }

    private static bool AreVisible(string text)
    {
        for (var at = 0; at < text.Length; )
        {
            if (
                !Rune.TryGetRuneAt(text, at, out var rune)
                || Rune.GetUnicodeCategory(rune)
                    is UnicodeCategory.Control
                        or UnicodeCategory.Format
                        or UnicodeCategory.SpaceSeparator
                        or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator
                        or UnicodeCategory.NonSpacingMark
                        or UnicodeCategory.EnclosingMark
            )
            {
                return false;
            }
            at += rune.Utf16SequenceLength;
        }
        return true;
    }
}
