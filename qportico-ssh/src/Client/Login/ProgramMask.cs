using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using QPortico.Core.Ssh;

namespace QPortico.Ssh.Client.Login;

/// <summary>
/// Puts <c>...</c> in place of what a text repeats of a program's arguments, which can hold a password.
/// </summary>
/// <remarks>
/// <para>
/// Masked is every part of an argument that has <see cref="Shortest"/> or more characters and lies between two of its
/// separators or ends, the longest first. The parts of <c>--login=ann:flagword</c> are <c>--login</c>, <c>ann:flagword</c>,
/// <c>flagword</c> and the whole. The value of <c>-pflagword</c> is a part too.
/// </para>
/// <para>
/// The host, port and user of the destination stay. A user name with a colon does not, because a password can follow it.
/// </para>
/// </remarks>
internal sealed class ProgramMask
{
    /// <summary>The fewest characters of a part. Shorter ones are in too many words.</summary>
    internal const int Shortest = 4;

    private const string _mask = "...";
    private const string _separators = " \t'\"`=:,;@/\\|&<>(){}[]?#";

    private readonly string[] _kept;

    /// <summary>Where a part can start, by its first characters.</summary>
    private readonly FrozenDictionary<string, (string Argument, int At)[]> _starts;

    /// <summary>Prepares the mask.</summary>
    /// <param name="arguments">The arguments of the program.</param>
    /// <param name="target">The destination.</param>
    internal ProgramMask(IEnumerable<string> arguments, SshTarget target)
    {
        string[] kept =
        [
            target.Host,
            target.Port.ToString(CultureInfo.InvariantCulture),
            target.User.Contains(':', StringComparison.Ordinal) ? "" : target.User,
        ];
        _kept = [.. kept.Where(each => each.Length > 0).OrderByDescending(each => each.Length)];
        _starts = arguments
            .Distinct()
            .SelectMany(Starts)
            .GroupBy(start => start.Argument.Substring(start.At, Shortest))
            .ToFrozenDictionary(group => group.Key, group => group.ToArray());
    }

    /// <summary>Returns the start of a text with the arguments masked.</summary>
    /// <param name="text">The text.</param>
    /// <param name="length">
    /// The characters of it to return. A part that starts in them is masked as a whole only when the text has all of it.
    /// </param>
    internal string Apply(string text, int length)
    {
        var spared = Spared(text);
        var lookup = _starts.GetAlternateLookup<ReadOnlySpan<char>>();
        var result = new StringBuilder();
        // The end of the last mask.
        var hidden = 0;
        for (var at = 0; at < length; at++)
        {
            if (
                at + Shortest <= text.Length
                && lookup.TryGetValue(text.AsSpan(at, Shortest), out var starts)
            )
            {
                var size = starts.Max(start => Longest(start, text.AsSpan(at)));
                var end = at + size;
                if (size > 0 && end > Math.Max(hidden, spared[at]))
                {
                    if (at >= hidden)
                    {
                        result.Append(_mask);
                    }
                    hidden = end;
                }
            }
            if (at >= hidden)
            {
                result.Append(text[at]);
            }
        }
        return result.ToString();
    }

    private static IEnumerable<(string Argument, int At)> Starts(string argument)
    {
        for (var at = 0; at + Shortest <= argument.Length; at++)
        {
            // The last one is the value of an option of one letter, as in "-pflagword".
            if (
                at == 0
                || (
                    !IsSeparator(argument[at])
                    && (
                        IsSeparator(argument[at - 1])
                        || (
                            at > 1
                            && argument[at - 2] == '-'
                            && argument[at - 1] != '-'
                            && (at == 2 || IsSeparator(argument[at - 3]))
                        )
                    )
                )
            )
            {
                yield return (argument, at);
            }
        }
    }

    /// <summary>Returns the length of the longest part that starts a text and is not kept, or 0.</summary>
    private int Longest((string Argument, int At) start, ReadOnlySpan<char> text)
    {
        var rest = start.Argument.AsSpan(start.At);
        for (var length = rest.CommonPrefixLength(text); length >= Shortest; length--)
        {
            if ((length == rest.Length || IsSeparator(rest[length])) && !IsKept(rest[..length]))
            {
                return length;
            }
        }
        return 0;
    }

    /// <summary>Reports whether a part has nothing but separators and values that stay.</summary>
    private bool IsKept(ReadOnlySpan<char> part)
    {
        while (part.Length > 0)
        {
            var length = IsSeparator(part[0]) ? 1 : 0;
            foreach (var value in _kept)
            {
                if (
                    part.StartsWith(value, StringComparison.Ordinal)
                    && (part.Length == value.Length || IsSeparator(part[value.Length]))
                )
                {
                    length = value.Length;
                    break;
                }
            }
            if (length == 0)
            {
                return false;
            }
            part = part[length..];
        }
        return true;
    }

    /// <summary>
    /// Returns for each place the end of the value to keep that covers it, or 0. A part inside such a value is not
    /// masked: the word <c>river</c> in a script leaves the host <c>river.example</c> readable.
    /// </summary>
    private int[] Spared(string text)
    {
        var ends = new int[text.Length];
        foreach (var value in _kept)
        {
            for (
                var at = text.IndexOf(value, StringComparison.Ordinal);
                at >= 0;
                at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal)
            )
            {
                for (var place = at; place < at + value.Length; place++)
                {
                    ends[place] = Math.Max(ends[place], at + value.Length);
                }
            }
        }
        return ends;
    }

    private static bool IsSeparator(char letter) =>
        _separators.Contains(letter, StringComparison.Ordinal);
}
