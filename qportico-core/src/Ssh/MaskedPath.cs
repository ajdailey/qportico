using System.Text;
using QPortico.Core.Util;

namespace QPortico.Core.Ssh;

/// <summary>
/// A path with user names in it. It is found by the text in front of the first name, so the same name elsewhere stays.
/// </summary>
/// <param name="texts">What is between the names, one more than there are names.</param>
/// <param name="names">The names, each with its token.</param>
internal sealed class MaskedPath(
    IReadOnlyList<string> texts,
    IReadOnlyList<(string Name, string Token)> names
)
{
    private const string _cut = "...";

    private static readonly char[] _separators = ['/', '\\'];

    /// <summary>
    /// What the path ends with, from the folder or file with the first name on: a link can lead to it on another way.
    /// Null for a name that has nothing else beside it.
    /// </summary>
    private readonly (string Path, string Shown)? _end = End(texts, names);

    /// <summary>Makes the forms in which the path can be in a line.</summary>
    internal static IEnumerable<MaskedPath> Create(
        string path,
        string marked,
        IReadOnlyList<NameMark> marks
    )
    {
        List<string> texts = [""];
        List<(string, string)> names = [];
        foreach (var letter in marked)
        {
            if (marks.FirstOrDefault(mark => mark.Character == letter) is { Name: not null } mark)
            {
                names.Add((mark.Name, mark.Token));
                texts.Add("");
            }
            else
            {
                texts[^1] += letter;
            }
        }
        var joined = texts[0] + string.Concat(names.Zip(texts.Skip(1), (n, t) => n.Item1 + t));
        if (joined != path)
        {
            // The marks are not where the names are, so the whole path is hidden.
            (texts, names) = (["", ""], [(path, _cut)]);
        }
        var plain = new MaskedPath(texts, names);
        var clean = new MaskedPath(
            [.. texts.Select(Clean)],
            [.. names.Select(each => (Clean(each.Item1), each.Item2))]
        );
        return Clean(path) == path ? [plain] : [plain, clean];
    }

    /// <summary>Returns a text with tokens in place of the names.</summary>
    internal static string Apply(IReadOnlyList<MaskedPath> paths, string text)
    {
        if (paths.Count == 0)
        {
            return text;
        }
        var result = new StringBuilder(text.Length);
        for (var at = 0; at < text.Length; )
        {
            var (length, shown) = (0, "");
            foreach (var path in paths)
            {
                if (path.Match(text, at) is { } found && found.Length > length)
                {
                    (length, shown) = found;
                }
            }
            result.Append(length > 0 ? shown : text[at]);
            at += Math.Max(length, 1);
        }
        return result.ToString();
    }

    private static string Clean(string text) => HostText.Line(text, int.MaxValue);

    /// <summary>Finds the path, its start up to a folder with a name, or what a cut has left of it.</summary>
    /// <returns>How much of the text it is, and what the log shows for it.</returns>
    private (int Length, string Shown)? Match(string text, int at)
    {
        var rest = text.AsSpan(at);
        if (!rest.StartsWith(texts[0], StringComparison.Ordinal) || IsInside(text, at))
        {
            return MatchEnd(rest);
        }
        var shown = new StringBuilder(texts[0]);
        var length = texts[0].Length;
        var hasName = false;
        for (var i = 0; i < names.Count; i++)
        {
            var (name, token) = names[i];
            var left = rest[length..];
            var same = left.CommonPrefixLength(name);
            if (same < name.Length)
            {
                if (same > 0 && left[same..].StartsWith(_cut, StringComparison.Ordinal))
                {
                    return (length + same, shown.Append(token).ToString());
                }
                break;
            }
            left = left[same..];
            if (!Goes(left, texts[i + 1], isLast: i + 1 == names.Count))
            {
                break;
            }
            hasName = true;
            shown.Append(token);
            length += same;
            if (!left.StartsWith(texts[i + 1], StringComparison.Ordinal))
            {
                break;
            }
            shown.Append(texts[i + 1]);
            length += texts[i + 1].Length;
        }
        return hasName ? (length, shown.ToString()) : MatchEnd(rest);
    }

    private (int Length, string Shown)? MatchEnd(ReadOnlySpan<char> rest) =>
        _end is { } end
        && rest.StartsWith(end.Path, StringComparison.Ordinal)
        && !StartsWithLetter(rest[end.Path.Length..])
            ? (end.Path.Length, end.Shown)
            : null;

    /// <summary>
    /// Whether what follows a name is the rest of the word, so that <c>annex</c> is not taken for <c>ann</c>. What comes
    /// after the word can differ, as for a file with another ending.
    /// </summary>
    private static bool Goes(ReadOnlySpan<char> left, string next, bool isLast)
    {
        var word = next.TakeWhile(char.IsLetterOrDigit).Count();
        var same = left.CommonPrefixLength(next.AsSpan(0, word));
        return same < word
            ? left[same..].StartsWith(_cut, StringComparison.Ordinal)
            : word == next.Length && !isLast || !StartsWithLetter(left[word..]);
    }

    /// <summary>A name right below the root is not each folder of this name.</summary>
    private bool IsInside(string text, int at) =>
        texts[0].Length == 1 && at > 0 && char.IsLetterOrDigit(text[at - 1]);

    private static bool StartsWithLetter(ReadOnlySpan<char> text) =>
        text.Length > 0 && char.IsLetterOrDigit(text[0]);

    private static (string Path, string Shown)? End(
        IReadOnlyList<string> texts,
        IReadOnlyList<(string Name, string Token)> names
    )
    {
        var start = texts[0].LastIndexOfAny(_separators);
        if (start < 0)
        {
            return null;
        }
        var first = texts[0][start..];
        return first.Length == 1 && names.Count == 1 && texts[1].Length == 0
            ? null
            : (
                first + string.Concat(names.Zip(texts.Skip(1), (n, t) => n.Name + t)),
                first + string.Concat(names.Zip(texts.Skip(1), (n, t) => n.Token + t))
            );
    }
}
