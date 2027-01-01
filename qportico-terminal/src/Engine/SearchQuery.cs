using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Finds one text or pattern in composed text, see <see cref="ComposedText"/>. Any thread can use
/// it. The words of the user and the text of the terminal are
/// private: exceptions of .NET that hold them do not leave this class.
/// </summary>
/// <remarks>
/// Patterns run in the interpreter that backtracks. <c>NonBacktracking</c> checks no time while it
/// builds its states, so that one look took over a minute with a limit of 100 ms.
/// </remarks>
internal sealed class SearchQuery
{
    /// <summary>
    /// The longest one look for a pattern takes, and the time after which a part of a line gets no
    /// further one.
    /// </summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(500);

    private readonly string _text;
    private readonly bool _wholeWord;
    private readonly StringComparison _comparison;
    private readonly Regex? _pattern;

    private SearchQuery(TerminalSearch search, string text, Regex? pattern)
    {
        _text = ComposedText.Compose(text);
        _wholeWord = search.WholeWord;
        _comparison = search.MatchCase
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        _pattern = pattern;
    }

    /// <summary>True for a pattern, which can take long.</summary>
    internal bool IsPattern => _pattern != null;

    /// <summary>Checks a search.</summary>
    /// <param name="search">What to search for.</param>
    /// <param name="query">The query, or null when it is refused.</param>
    /// <param name="longest">The limit of one look; null for <see cref="Longest"/>.</param>
    internal static SearchStart Create(
        TerminalSearch search,
        out SearchQuery? query,
        TimeSpan? longest = null
    )
    {
        var limit = longest ?? Longest;
        query = null;
        if (search.Text.Length > TerminalSearch.MostText)
        {
            return SearchStart.TooLarge;
        }
        var text = Shown(search.Text);
        if (text.Length == 0)
        {
            return SearchStart.Empty;
        }
        if (!search.IsPattern)
        {
            query = new SearchQuery(search, text, null);
            return SearchStart.Ready;
        }
        // No cell holds a control character, and a line end would end a comment in the pattern.
        if (search.Text.Any(char.IsControl))
        {
            return SearchStart.Invalid;
        }
        var composed = ComposePattern(search.Text);
        if (PatternSize.Of(composed) > PatternSize.Largest)
        {
            return SearchStart.TooLarge;
        }
        try
        {
            // Alone first: with a group around it, "a)(b" would be valid.
            var pattern = Compile(composed, search.MatchCase, limit);
            if (search.WholeWord)
            {
                pattern = Compile($@"\b(?:{composed})\b", search.MatchCase, limit);
            }
            query = new SearchQuery(search, text, pattern);
            return SearchStart.Ready;
        }
        catch (ArgumentException)
        {
            // The result tells it; the message holds the pattern.
            return SearchStart.Invalid;
        }
    }

    /// <summary>Finds the first match that starts at or after a place. It can be empty.</summary>
    /// <param name="text">The whole text, which also tells what stands before the place.</param>
    /// <param name="from">The place.</param>
    /// <returns>The match, or null.</returns>
    /// <exception cref="TimeoutException">It took longer than <see cref="Longest"/>.</exception>
    internal Range? Next(ReadOnlySpan<char> text, int from)
    {
        if (_pattern != null)
        {
            return NextOfPattern(_pattern, text, from);
        }
        while (text[from..].IndexOf(_text, _comparison) is >= 0 and var distance)
        {
            var start = from + distance;
            var end = start + _text.Length;
            if (!_wholeWord || IsEdge(text, start) && IsEdge(text, end))
            {
                return start..end;
            }
            from = start + 1;
        }
        return null;
    }

    /// <summary>
    /// Composes the characters of a pattern that show. Its signs stay: a mark after <c>\w</c> or
    /// <c>(?=</c> would otherwise turn them into another character.
    /// </summary>
    private static string ComposePattern(string pattern)
    {
        var composed = new StringBuilder();
        for (var (at, start) = (0, 0); start < pattern.Length; start = at)
        {
            at = start;
            while (at < pattern.Length && SignAt(pattern, at) == 0)
            {
                at++;
            }
            var part = Shown(pattern[start..at]);
            var sign = at < pattern.Length ? SignAt(pattern, at) : 0;
            composed.Append(ComposedText.Compose($"{part}{pattern.AsSpan(at, sign)}"));
            at += sign;
        }
        return composed.ToString();
    }

    /// <summary>
    /// Leaves out the characters that show nothing, as <see cref="SearchText"/> does. Half a
    /// surrogate pair stays.
    /// </summary>
    private static string Shown(string text)
    {
        var shown = new StringBuilder(text.Length);
        for (var at = 0; at < text.Length; )
        {
            Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out var length);
            shown.Append(text, at, IgnorableTable.Contains(rune.Value) ? 0 : length);
            at += length;
        }
        return shown.ToString();
    }

    /// <summary>The length of an escape or of the start of a group, or 0 for another character.</summary>
    private static int SignAt(string pattern, int at)
    {
        var rest = pattern.AsSpan(at);
        var length = rest switch
        {
            ['\\', 'u', ..] => 6,
            ['\\', 'x', ..] => 4,
            ['\\', 'c', ..] => 3,
            ['\\', ..] => 2,
            ['(', '?', .. var group] => group.IndexOfAny(":=!>)") + 3,
            _ => 0,
        };
        return Math.Min(length, rest.Length);
    }

    private static Regex Compile(string pattern, bool matchCase, TimeSpan limit) =>
        new(
            pattern,
            RegexOptions.CultureInvariant
                | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase),
            limit
        );

    private static Range? NextOfPattern(Regex pattern, ReadOnlySpan<char> text, int from)
    {
        try
        {
            foreach (var match in pattern.EnumerateMatches(text, from))
            {
                return match.Index..(match.Index + match.Length);
            }
            return null;
        }
        catch (RegexMatchTimeoutException)
        {
            // It holds the pattern and the text, so it goes no further.
            throw new TimeoutException("A pattern took too long.");
        }
    }

    /// <summary>Tells whether no word goes on across a place.</summary>
    private static bool IsEdge(ReadOnlySpan<char> text, int at)
    {
        Rune.DecodeLastFromUtf16(text[..at], out var before, out _);
        Rune.DecodeFromUtf16(text[at..], out var after, out _);
        return at == 0 || at == text.Length || !IsWord(before) || !IsWord(after);
    }

    private static bool IsWord(Rune rune) =>
        Rune.IsLetterOrDigit(rune)
        || Rune.GetUnicodeCategory(rune)
            is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark
                or UnicodeCategory.ConnectorPunctuation;
}
