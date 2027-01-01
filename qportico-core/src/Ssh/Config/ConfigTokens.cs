using System.Globalization;
using System.Text;

namespace QPortico.Core.Ssh.Config;

/// <summary>Whether a value could be filled in.</summary>
internal enum ConfigExpansion
{
    /// <summary>It is complete.</summary>
    Done,

    /// <summary>
    /// It needs something that is not there: a variable, a token we have no value for, another user's home
    /// folder, or a full path.
    /// </summary>
    Unusable,

    /// <summary>It has a token or variable that is not written correctly.</summary>
    Damaged,
}

/// <summary>
/// Fills in the tokens of ssh_config(5), such as <c>%h</c>, once: what comes in is not read again.
/// </summary>
/// <param name="query">The host and this computer.</param>
/// <param name="host">The host to connect to.</param>
/// <param name="user">The user name on the host.</param>
/// <param name="port">The port.</param>
/// <param name="alias">The name for the key check.</param>
/// <param name="jump">The value of <c>ProxyJump</c>, or an empty text.</param>
internal sealed class ConfigTokens(
    ConfigQuery query,
    string host,
    string user,
    int port,
    string alias = "",
    string jump = ""
)
{
    /// <summary>The tokens of <c>Hostname</c>.</summary>
    internal const string OfHost = "h";

    /// <summary>The tokens of <c>ProxyJump</c>.</summary>
    internal const string OfProxy = "hnpr";

    /// <summary>The tokens of most other values.</summary>
    internal const string OfMost = "Cdhijklnpru" + "L";

    /// <summary>The tokens of <c>User</c>.</summary>
    internal const string OfUser = "dhijklnpu" + "L";

    /// <summary>The longest text that can come out.</summary>
    internal const int Longest = 65_536;

    /// <summary>The longest path; Windows throws an exception for one of 32,768.</summary>
    internal const int LongestPath = 16_384;

    /// <summary>
    /// What stands in a path for the user name on the host, and for a <c>ProxyJump</c> that has one. Both are private
    /// characters, and one that is in the configuration file too does no harm: the mask then hides the whole path.
    /// </summary>
    private readonly NameMark[] _marks =
    [
        new('\uE000', user, "%r"),
        .. jump.Contains('@', StringComparison.Ordinal)
            ? [new('\uE001', jump, "%j")]
            : Array.Empty<NameMark>(),
    ];

    /// <summary>Fills in a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="allowed">The letters of the tokens it can have.</param>
    /// <param name="variables">Whether it can have <c>${NAME}</c>.</param>
    /// <param name="result">The complete text; empty when it is not complete.</param>
    internal ConfigExpansion Expand(
        string text,
        string allowed,
        bool variables,
        out string result
    ) => Expand(text, allowed, variables, inPath: false, [], out result);

    /// <summary>
    /// Fills in a path and makes it a full one. <c>~</c> in front is the user's home folder. A token must be
    /// a plain name, so that a host cannot lead to another folder.
    /// </summary>
    /// <param name="text">The path as written.</param>
    /// <param name="folder">Where a relative path starts; null allows none.</param>
    /// <param name="result">The full path; empty when it is not complete.</param>
    internal ConfigExpansion ExpandPath(string text, string? folder, out string result)
    {
        var start = "";
        if (text.StartsWith('~'))
        {
            if (text.Length > 1 && text[1] != '/' && text[1] != Path.DirectorySeparatorChar)
            {
                result = "";
                return ConfigExpansion.Unusable;
            }
            start = query.Home;
            text = text[1..];
        }
        var expansion = Expand(text, OfMost, variables: true, inPath: true, [], out result);
        if (expansion != ConfigExpansion.Done)
        {
            return expansion;
        }
        result = start + result;
        if (result.Length == 0)
        {
            return ConfigExpansion.Damaged;
        }
        if (folder is null && !Path.IsPathFullyQualified(result))
        {
            result = "";
            return ConfigExpansion.Unusable;
        }
        if (result.Length + (folder?.Length ?? 0) > LongestPath)
        {
            result = "";
            return ConfigExpansion.Damaged;
        }
        result = Full(result, folder);
        if (query.LogMask is { } mask)
        {
            mask.AddPath(result, Marked(start, text, folder), _marks);
        }
        return ConfigExpansion.Done;
    }

    /// <summary>Tells the log mask about a file that a pattern of <see cref="ExpandPath"/> has found.</summary>
    /// <param name="text">The pattern as written.</param>
    /// <param name="folder">Where a relative one starts.</param>
    /// <param name="pattern">The pattern as filled in.</param>
    /// <param name="path">The file.</param>
    internal void Found(string text, string? folder, string pattern, string path)
    {
        if (query.LogMask is not { } mask || path == pattern)
        {
            return;
        }
        var (start, rest) = text.StartsWith('~') ? (query.Home, text[1..]) : ("", text);
        var marked = Marked(start, rest, folder).Split(Path.DirectorySeparatorChar);
        var filled = pattern.Split(Path.DirectorySeparatorChar);
        var found = path.Split(Path.DirectorySeparatorChar);
        if (marked.Length != found.Length || filled.Length != found.Length)
        {
            return;
        }
        for (var i = 0; i < found.Length; i++)
        {
            if (marked[i] == filled[i])
            {
                marked[i] = found[i];
            }
            else if (filled[i] != found[i])
            {
                // A wildcard beside the name.
                marked[i] = found[i]
                    .Replace(user, $"{_marks[0].Character}", StringComparison.Ordinal);
            }
        }
        mask.AddPath(path, string.Join(Path.DirectorySeparatorChar, marked), _marks);
    }

    /// <summary>Fills in a path that can be filled in, with the marks in place of the names.</summary>
    private string Marked(string start, string text, string? folder)
    {
        Expand(text, OfMost, variables: true, inPath: true, _marks, out var marked);
        return Full(start + marked, folder);
    }

    private static string Full(string path, string? folder) =>
        folder is null ? Path.GetFullPath(path) : Path.GetFullPath(path, folder);

    private ConfigExpansion Expand(
        string text,
        string allowed,
        bool variables,
        bool inPath,
        NameMark[] marks,
        out string result
    )
    {
        result = "";
        var full = new StringBuilder();
        for (var at = 0; at < text.Length; at++)
        {
            string? value;
            if (text[at] == '%')
            {
                at++;
                if (at == text.Length || (text[at] != '%' && !allowed.Contains(text[at])))
                {
                    return ConfigExpansion.Damaged;
                }
                value = marks.FirstOrDefault(mark => mark.Token[1] == text[at])
                    is { Name: not null } mark
                    ? $"{mark.Character}"
                    : Token(text[at]);
                if (inPath && value is not null && !(text[at] is '%' or 'd'))
                {
                    value = query.Os.IsFileName(value) ? value : null;
                }
            }
            else if (variables && text.AsSpan(at).StartsWith("${"))
            {
                var end = text.IndexOf('}', at);
                if (end < at + 3)
                {
                    return ConfigExpansion.Damaged;
                }
                value = query.Environment.GetValueOrDefault(text[(at + 2)..end]);
                at = end;
            }
            else
            {
                full.Append(text[at]);
                continue;
            }
            if (value is null || value.Contains('\0', StringComparison.Ordinal))
            {
                return ConfigExpansion.Unusable;
            }
            full.Append(value);
            if (full.Length > Longest)
            {
                return ConfigExpansion.Damaged;
            }
        }
        result = full.ToString();
        return ConfigExpansion.Done;
    }

    /// <summary>
    /// Returns the value of a token. <c>%C</c> hashes the name <c>%l</c>, which can need a DNS query, and
    /// nothing here looks a name up for a token.
    /// </summary>
    private string? Token(char letter) =>
        letter switch
        {
            '%' => "%",
            'd' => query.Home,
            'h' => host,
            'i' => query.UserNumber?.ToString(CultureInfo.InvariantCulture),
            'j' => jump,
            'k' => alias.Length > 0 ? alias : query.Host,
            'L' => query.MachineName.Split('.')[0],
            'n' => query.Host,
            'p' => port.ToString(CultureInfo.InvariantCulture),
            'r' => user,
            'u' => query.LocalUser,
            _ => null,
        };
}
