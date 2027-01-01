using System.Text;

namespace QPortico.Core.Ssh;

/// <summary>
/// An environment variable for the programs on a host. The value of <c>LANG</c> and of the
/// <c>LC_</c> variables of a locale always names UTF-8, the only encoding of the terminal. The text
/// form leaves the value out, as it can be a secret.
/// </summary>
public sealed record SshVariable
{
    /// <summary>The most characters of a name.</summary>
    public const int LongestName = 64;

    /// <summary>The most bytes of a value in UTF-8.</summary>
    public const int LongestValue = 4_096;

    private const int _longestLocalePart = 16;

    private static readonly string[] _localeNames =
    [
        "LANG",
        "LC_ALL",
        "LC_ADDRESS",
        "LC_COLLATE",
        "LC_CTYPE",
        "LC_IDENTIFICATION",
        "LC_MEASUREMENT",
        "LC_MESSAGES",
        "LC_MONETARY",
        "LC_NAME",
        "LC_NUMERIC",
        "LC_PAPER",
        "LC_TELEPHONE",
        "LC_TIME",
    ];

    /// <summary>Checks and creates a variable.</summary>
    /// <param name="name">ASCII letters, digits and <c>_</c>; no digit in front.</param>
    /// <param name="value">Text without control characters.</param>
    /// <exception cref="ArgumentException">
    /// The name or value is not allowed or too long, or a locale variable has no locale.
    /// </exception>
    public SshVariable(string name, string value)
    {
        if (
            name.Length is 0 or > LongestName
            || char.IsAsciiDigit(name[0])
            || !name.All(IsNameCharacter)
        )
        {
            throw new ArgumentException("Not the name of a variable.", nameof(name));
        }
        if (value.Any(char.IsControl) || Encoding.UTF8.GetByteCount(value) > LongestValue)
        {
            throw new ArgumentException(
                $"The value of {name} has a control character or is too long.",
                nameof(value)
            );
        }
        Name = name;
        Value = !_localeNames.Contains(name)
            ? value
            : ToUtf8Locale(value)
                ?? throw new ArgumentException(
                    $"The value of {name} is not a locale.",
                    nameof(value)
                );
    }

    /// <summary>The name.</summary>
    public string Name { get; }

    /// <summary>The value.</summary>
    public string Value { get; }

    /// <summary>
    /// Changes the encoding of a locale to UTF-8: <c>de_DE.ISO-8859-1</c> becomes
    /// <c>de_DE.UTF-8</c>, and <c>POSIX</c> becomes <c>C.UTF-8</c>.
    /// </summary>
    /// <param name="locale">Language, region, encoding and modifier, as POSIX writes them.</param>
    /// <returns>
    /// The locale, or null for any other text, such as the <c>UTF-8</c> that macOS uses alone.
    /// </returns>
    public static string? ToUtf8Locale(string locale)
    {
        var (rest, modifier) = Cut(locale, '@');
        (rest, var encoding) = Cut(rest, '.');
        var (language, region) = Cut(rest, '_');
        if (
            !IsPart(language, char.IsAsciiLetter)
            || !(region is null || IsPart(region, char.IsAsciiLetterOrDigit))
            || !(encoding is null || IsPart(encoding, IsEncodingCharacter))
            || !(modifier is null || IsPart(modifier, char.IsAsciiLetterOrDigit))
        )
        {
            return null;
        }
        // The modifier for the euro sign only chooses an encoding; others choose a script.
        var end = modifier is null or "euro" ? "" : "@" + modifier;
        return (rest == "POSIX" ? "C" : rest) + ".UTF-8" + end;
    }

    /// <summary>Returns the name only.</summary>
    public override string ToString() => Name;

    private static (string Before, string? After) Cut(string text, char mark)
    {
        var at = text.IndexOf(mark, StringComparison.Ordinal);
        return at < 0 ? (text, null) : (text[..at], text[(at + 1)..]);
    }

    private static bool IsPart(string text, Func<char, bool> allowed) =>
        text.Length is > 0 and <= _longestLocalePart && text.All(allowed);

    private static bool IsNameCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    private static bool IsEncodingCharacter(char c) => IsNameCharacter(c) || c == '-';
}
