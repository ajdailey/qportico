using System.Text;

namespace QPortico.Ssh.Client.Proxy;

/// <summary>One login a proxy offers.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Parameters">
/// Its parameters, without quotation marks; null when one is damaged, too long, double or one too many.
/// </param>
internal sealed record HttpChallenge(string Name, IReadOnlyDictionary<string, string>? Parameters);

/// <summary>Reads the logins in a <c>Proxy-Authenticate</c> line (RFC 9110 Sec 11.3).</summary>
internal static class HttpChallenges
{
    /// <summary>The name of the line.</summary>
    internal const string LineName = "Proxy-Authenticate";

    /// <summary>The most logins that are named.</summary>
    internal const int Most = 8;

    /// <summary>The most characters of a name.</summary>
    internal const int LongestName = 32;

    /// <summary>The most parameters of one login.</summary>
    internal const int MostParameters = 32;

    /// <summary>The most characters of a parameter.</summary>
    internal const int LongestValue = 1_024;

    /// <summary>
    /// Returns the logins in one line. Logins and the parameters of each stand in one list: a part is a login
    /// unless its first word is followed by an equals sign. A damaged part that has the word Digest in it counts as
    /// a Digest that cannot be used: the damage can hide an offer.
    /// </summary>
    /// <param name="value">The line without its name.</param>
    internal static IEnumerable<HttpChallenge> Read(string value)
    {
        string? name = null;
        Dictionary<string, string>? parameters = null;
        foreach (var part in Parts(value))
        {
            var text = part.Trim(' ', '\t');
            if (text.Length == 0)
            {
                continue;
            }
            var end = WordLength(text);
            var rest = text[end..].TrimStart(' ', '\t');
            var isName =
                end is > 0 and <= LongestName
                && (end == text.Length || text[end] is ' ' or '\t')
                && !rest.StartsWith('=');
            if (isName)
            {
                if (name is not null)
                {
                    yield return new(name, parameters);
                }
                (name, parameters) = (text[..end], NewParameters());
                text = rest;
            }
            if (text.Length > 0 && !(parameters is not null && Add(parameters, text)))
            {
                parameters = null;
                if (NamesDigest(text))
                {
                    yield return new(DigestChallenge.Scheme, null);
                }
            }
        }
        if (name is not null)
        {
            yield return new(name, parameters);
        }
    }

    /// <summary>
    /// Whether a whole line offers Digest behind a blank before the colon. RFC 9112 Sec 5.1 forbids that blank, so
    /// the line is not read.
    /// </summary>
    internal static bool IsDamagedDigest(string line) =>
        line.StartsWith(LineName, StringComparison.OrdinalIgnoreCase)
        && line[LineName.Length..] is [' ' or '\t', ..] rest
        && rest.TrimStart(' ', '\t') is [':', .. var value]
        && NamesDigest(value);

    private static bool NamesDigest(string text) =>
        text.Contains(DigestChallenge.Scheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a list of parameters alone, as in <c>Proxy-Authentication-Info</c>.</summary>
    /// <returns>The parameters; null when one is damaged.</returns>
    internal static IReadOnlyDictionary<string, string>? ReadParameters(string value)
    {
        var parameters = NewParameters();
        return Parts(value)
            .Select(part => part.Trim(' ', '\t'))
            .Where(text => text.Length > 0)
            .All(text => Add(parameters, text))
            ? parameters
            : null;
    }

    private static Dictionary<string, string> NewParameters() =>
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds <c>name=value</c> or <c>name="value"</c>.</summary>
    /// <returns>False when it is neither, or breaks a bound.</returns>
    private static bool Add(Dictionary<string, string> parameters, string text)
    {
        var end = WordLength(text);
        var rest = text[end..].TrimStart(' ', '\t');
        if (end is 0 or > LongestName || !rest.StartsWith('='))
        {
            return false;
        }
        var value = rest[1..].TrimStart(' ', '\t');
        var read =
            value.StartsWith('"') ? Unquote(value)
            : value.Length > 0 && WordLength(value) == value.Length ? value
            : null;
        return read is { Length: <= LongestValue }
            && parameters.Count < MostParameters
            && parameters.TryAdd(text[..end], read);
    }

    /// <summary>Takes the quotation marks and the backslashes away.</summary>
    /// <returns>Null when it does not end with the second mark, or has a control character.</returns>
    private static string? Unquote(string quoted)
    {
        var text = new StringBuilder();
        for (var i = 1; i < quoted.Length; i++)
        {
            if (quoted[i] == '"')
            {
                return i == quoted.Length - 1 ? text.ToString() : null;
            }
            if (quoted[i] == '\\' && ++i == quoted.Length)
            {
                return null;
            }
            if (quoted[i] is (< ' ' and not '\t') or '\u007f')
            {
                return null;
            }
            text.Append(quoted[i]);
        }
        return null;
    }

    /// <summary>Splits at the commas that are not inside quotation marks.</summary>
    private static IEnumerable<string> Parts(string value)
    {
        var start = 0;
        var isQuoted = false;
        for (var i = 0; i < value.Length; i++)
        {
            if (isQuoted && value[i] == '\\')
            {
                i++;
            }
            else if (value[i] == '"')
            {
                isQuoted = !isQuoted;
            }
            else if (value[i] == ',' && !isQuoted)
            {
                yield return value[start..i];
                start = i + 1;
            }
        }
        yield return value[start..];
    }

    private static int WordLength(string text) => text.TakeWhile(IsWordCharacter).Count();

    private static bool IsWordCharacter(char c) =>
        char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c);
}
