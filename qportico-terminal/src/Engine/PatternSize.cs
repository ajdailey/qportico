namespace QPortico.Terminal.Engine;

/// <summary>
/// Estimates how large a regular expression is once its counted repetitions are written out. Its time
/// limit does not cover the memory .NET takes for large counts. The estimate can be too high, never
/// too low.
/// </summary>
internal static class PatternSize
{
    /// <summary>The largest size. <c>a{2147483647}</c> alone took over 1 GB.</summary>
    internal const int Largest = 500;

    /// <summary>Gives the size, at most <see cref="Largest"/> + 1.</summary>
    /// <param name="pattern">The pattern, which can be invalid, without control characters.</param>
    internal static int Of(string pattern)
    {
        if (IsUnclear(pattern))
        {
            return Largest + 1;
        }
        // The groups around the current place: their size so far, and that of their last part.
        var groups = new Stack<(int Size, int Last)>();
        var (size, last) = (0, 0);
        for (var at = 0; at < pattern.Length; at++)
        {
            switch (pattern[at])
            {
                case '(' when pattern.AsSpan(at).StartsWith("(?#", StringComparison.Ordinal):
                    at = End(pattern, at, ')');
                    continue;
                case '(':
                    groups.Push((size + last, 0));
                    (size, last) = (0, 1);
                    continue;
                case ')' when groups.TryPop(out var outer):
                    (size, last) = (outer.Size, size + last);
                    break;
                case '{' when Most(pattern, at) is { } count:
                    last = Limit((long)last * count);
                    at = End(pattern, at, '}');
                    break;
                case '?' or '*' or '+':
                    break;
                // In the free form, blanks can stand between a part and its repetition.
                case ' ':
                    size++;
                    break;
                default:
                    (size, last) = (size + last, 1);
                    at = LastOf(pattern, at);
                    break;
            }
            size = Limit(size);
        }
        foreach (var group in groups)
        {
            size = Limit((long)size + group.Size);
        }
        return Limit((long)size + last);
    }

    private static int Limit(long size) => (int)Math.Min(size, Largest + 1);

    private static int End(string pattern, int from, char end)
    {
        var at = pattern.IndexOf(end, from);
        return at < 0 ? pattern.Length : at;
    }

    /// <summary>Gives the largest count of <c>{n}</c>, <c>{n,}</c> or <c>{n,m}</c>, or null.</summary>
    private static int? Most(string pattern, int at)
    {
        var (most, count, digits) = (0, 0, 0);
        for (at++; at < pattern.Length; at++)
        {
            switch (pattern[at])
            {
                case >= '0' and <= '9':
                    count = Limit(count * 10L + pattern[at] - '0');
                    digits++;
                    break;
                case ',' when digits > 0:
                    (most, count) = (count, 0);
                    break;
                case '}' when digits > 0:
                    // {0} leaves the part out, but .NET reads it first.
                    return Math.Max(1, Math.Max(most, count));
                default:
                    return null;
            }
        }
        return null;
    }

    /// <summary>
    /// Finds the last character of an escape or a set, which are one part. A set to leave out,
    /// <c>[a-z-[aeiou]]</c>, can only stand at the end of another one: its bracket ends both here, and
    /// what is left counts as a character.
    /// </summary>
    private static int LastOf(string pattern, int at)
    {
        if (pattern[at] == '\\')
        {
            // \c takes one more character, which can be a bracket.
            return at + 1 < pattern.Length && pattern[at + 1] == 'c' ? at + 2 : at + 1;
        }
        if (pattern[at] != '[')
        {
            return at;
        }
        at++;
        if (at < pattern.Length && pattern[at] == '^')
        {
            at++;
        }
        // A bracket in the first place is a member of the set.
        for (var first = at; at < pattern.Length; at++)
        {
            if (pattern[at] == '\\')
            {
                at = LastOf(pattern, at);
            }
            else if (pattern[at] == ']' && at > first)
            {
                return at;
            }
        }
        return pattern.Length;
    }

    /// <summary>
    /// Tells whether a set can have an inner one that starts with a bracket. Where the outer one ends
    /// then depends on more than this class reads.
    /// </summary>
    private static bool IsUnclear(string pattern) =>
        pattern.Contains("-[]", StringComparison.Ordinal)
        || pattern.Contains("-[^]", StringComparison.Ordinal);
}
