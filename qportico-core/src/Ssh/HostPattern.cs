using System.Diagnostics.CodeAnalysis;

namespace QPortico.Core.Ssh;

/// <summary>
/// Compares a name with the patterns of known-hosts lines and of <c>~/.ssh/config</c>: <c>*</c>,
/// <c>?</c>, and <c>!</c> in front of a pattern that excludes. Only the case of ASCII letters is ever
/// ignored, since other letters can turn into an ASCII one: U+212A becomes <c>k</c>.
/// </summary>
public static class HostPattern
{
    /// <summary>
    /// The most comparisons for the names in a file, about a second of work. Only patterns made to be
    /// slow need more than a few for each byte. A comparison that reaches it gives no answer.
    /// </summary>
    public const long MostSteps = 250_000_000;

    /// <summary>Whether a list takes a name. One pattern that excludes it decides.</summary>
    /// <param name="patterns">Patterns separated by commas.</param>
    /// <param name="name">The name; with its ASCII letters in lower case unless the case counts.</param>
    /// <param name="steps">Grows by the comparisons made.</param>
    /// <param name="exactCase">Whether the case of a letter counts.</param>
    public static bool MatchesList(
        ReadOnlySpan<byte> patterns,
        ReadOnlySpan<byte> name,
        ref long steps,
        bool exactCase = false
    )
    {
        var found = false;
        foreach (var range in patterns.Split((byte)','))
        {
            var pattern = patterns[range];
            var excludes = pattern.StartsWith("!"u8);
            if (!Matches(excludes ? pattern[1..] : pattern, name, ref steps, exactCase))
            {
                continue;
            }
            if (excludes)
            {
                return false;
            }
            found = true;
        }
        return found;
    }

    /// <summary>
    /// Compares with one pattern. It goes back to the last <c>*</c> only, so the time is at most the
    /// pattern's length times the name's.
    /// </summary>
    /// <param name="pattern">The pattern, without <c>!</c>.</param>
    /// <param name="name">The name; with its ASCII letters in lower case unless the case counts.</param>
    /// <param name="steps">Grows by the comparisons made.</param>
    /// <param name="exactCase">Whether the case of a letter counts.</param>
    [ExcludeFromCodeCoverage(Justification = "The counters make it many times slower.")]
    public static bool Matches(
        ReadOnlySpan<byte> pattern,
        ReadOnlySpan<byte> name,
        ref long steps,
        bool exactCase = false
    )
    {
        var at = 0;
        var star = -1;
        var retry = 0;
        for (var i = 0; i < name.Length && steps <= MostSteps; steps++)
        {
            if (at < pattern.Length && pattern[at] == '*')
            {
                star = at++;
                retry = i;
            }
            else if (
                at < pattern.Length
                && (pattern[at] == '?' || (exactCase ? pattern[at] : Lower(pattern[at])) == name[i])
            )
            {
                at++;
                i++;
            }
            else if (star >= 0)
            {
                at = star + 1;
                i = ++retry;
            }
            else
            {
                return false;
            }
        }
        return !pattern[at..].ContainsAnyExcept((byte)'*');
    }

    /// <summary>Changes an ASCII letter to lower case.</summary>
    /// <param name="letter">A byte of a name.</param>
    public static byte Lower(byte letter) =>
        letter is >= (byte)'A' and <= (byte)'Z' ? (byte)(letter | 0x20) : letter;
}
