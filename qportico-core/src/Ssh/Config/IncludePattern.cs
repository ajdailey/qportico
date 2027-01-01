using System.Text;

namespace QPortico.Core.Ssh.Config;

/// <summary>
/// The path of an <c>Include</c>, with <c>*</c>, <c>?</c> and <c>[...]</c> in any part as <c>glob</c> has them. It
/// compares bytes, as OpenSSH does.
/// </summary>
/// <param name="Root">The start of the path.</param>
/// <param name="Parts">What follows, one for each folder.</param>
internal sealed record IncludePattern(string Root, IReadOnlyList<IncludeName> Parts)
{
    /// <summary>
    /// Reads a path. A class such as <c>[[:alpha:]]</c>, a bracket without an end and, outside Windows, a backslash are
    /// not supported: read in another way than by OpenSSH, they could leave out the file with the jump host.
    /// </summary>
    /// <param name="path">A full path.</param>
    /// <returns>Null when it has something that is not supported.</returns>
    internal static IncludePattern? Parse(string path)
    {
        if (Path.DirectorySeparatorChar != '\\' && path.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }
        var root = Path.GetPathRoot(path) ?? "";
        List<IncludeName> names = [];
        foreach (
            var part in path[root.Length..]
                .Split(
                    [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                    StringSplitOptions.RemoveEmptyEntries
                )
        )
        {
            if (IncludeName.Parse(part) is not { } name)
            {
                return null;
            }
            names.Add(name);
        }
        return new(root, names);
    }
}

/// <summary>One part of the path of an <c>Include</c>.</summary>
internal sealed class IncludeName
{
    private static readonly bool[] _any = [.. Enumerable.Repeat(true, 256)];

    /// <summary>What each byte of the name can be; null stands for a <c>*</c>.</summary>
    private readonly List<bool[]?> _bytes = [];

    private IncludeName(string text) => Text = text;

    /// <summary>The part as written.</summary>
    internal string Text { get; }

    /// <summary>Whether it is a pattern, and not the name itself.</summary>
    internal bool IsPattern { get; private set; }

    /// <summary>Reads a part; null for a bracket that is not supported.</summary>
    internal static IncludeName? Parse(string text)
    {
        var name = new IncludeName(text);
        if (!text.AsSpan().ContainsAny('*', '?', '['))
        {
            return name;
        }
        name.IsPattern = true;
        ReadOnlySpan<byte> left = Encoding.UTF8.GetBytes(text);
        while (!left.IsEmpty)
        {
            var letter = left[0];
            left = left[1..];
            if (letter != '[')
            {
                name._bytes.Add(
                    letter switch
                    {
                        (byte)'*' => null,
                        (byte)'?' => _any,
                        _ => Only(letter),
                    }
                );
            }
            else if (Set(ref left) is { } set)
            {
                name._bytes.Add(set);
            }
            else
            {
                return null;
            }
        }
        return name;
    }

    /// <summary>
    /// Whether the pattern takes a name. A hidden one needs a dot in front of the pattern, as in a shell. The time is
    /// at most the length of the pattern times that of the name.
    /// </summary>
    internal bool Matches(string text)
    {
        if (text.StartsWith('.') && !Text.StartsWith('.'))
        {
            return false;
        }
        var name = Encoding.UTF8.GetBytes(text);
        var (at, star, retry) = (0, -1, 0);
        for (var i = 0; i < name.Length; )
        {
            if (at < _bytes.Count && _bytes[at] is null)
            {
                star = at++;
                retry = i;
            }
            else if (at < _bytes.Count && _bytes[at]![name[i]])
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
        return _bytes.Skip(at).All(each => each is null);
    }

    private static bool[] Only(byte letter)
    {
        var set = new bool[256];
        set[letter] = true;
        return set;
    }

    /// <summary>
    /// Reads what follows a <c>[</c>, with the <c>]</c> at its end. A <c>]</c> in front stands for itself. Only a
    /// <c>!</c> means "not": OpenSSH takes <c>^</c> for itself, where a shell can take it for the same.
    /// </summary>
    /// <param name="left">The text; moves behind the set.</param>
    /// <returns>Null when the set has no end or a class in it.</returns>
    private static bool[]? Set(ref ReadOnlySpan<byte> left)
    {
        var set = new bool[256];
        var excludes = !left.IsEmpty && left[0] == '!';
        left = excludes ? left[1..] : left;
        for (var isFirst = true; !left.IsEmpty; isFirst = false)
        {
            var from = left[0];
            if (from == ']' && !isFirst)
            {
                left = left[1..];
                return excludes ? [.. set.Select(each => !each)] : set;
            }
            var isRange = left.Length > 2 && left[1] == '-' && left[2] != ']';
            var to = isRange ? left[2] : from;
            if (IsClass(left) || (isRange && IsClass(left[2..])))
            {
                return null;
            }
            for (int each = from; each <= to; each++)
            {
                set[each] = true;
            }
            left = left[(isRange ? 3 : 1)..];
        }
        return null;
    }

    private static bool IsClass(ReadOnlySpan<byte> text) =>
        text.Length > 1 && text[0] == '[' && text[1] is (byte)':' or (byte)'.' or (byte)'=';
}
