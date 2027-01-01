using System.Globalization;
using System.Text;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// The characters that belong to a word: letters, digits, the marks of scripts that write them as
/// characters of their own, and the set the user chose.
/// </summary>
internal sealed class WordRules
{
    private readonly HashSet<int> _others;

    /// <summary>Creates the rules.</summary>
    /// <param name="words">The characters besides letters, digits and marks.</param>
    internal WordRules(WordCharacters words) =>
        _others = [.. words.Text.EnumerateRunes().Select(rune => rune.Value)];

    /// <summary>Tells whether a character belongs to a word.</summary>
    /// <param name="scalar">The code point, not a surrogate.</param>
    internal bool Contains(int scalar)
    {
        var rune = new Rune(scalar);
        return Rune.IsLetterOrDigit(rune)
            || _others.Contains(scalar)
            || Rune.GetUnicodeCategory(rune) == UnicodeCategory.SpacingCombiningMark;
    }
}
