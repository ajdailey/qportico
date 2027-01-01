using System.Text;

namespace QPortico.Core.Ssh.Config;

/// <summary>A line with a keyword.</summary>
/// <param name="Number">Its number in the file, from 1.</param>
/// <param name="Keyword">The keyword, as written.</param>
/// <param name="Value">The rest without blanks at its ends; can be empty.</param>
internal readonly record struct ConfigLine(int Number, string Keyword, string Value);

/// <summary>Splits the text of a configuration file into lines and words.</summary>
internal static class ConfigText
{
    /// <summary>The most characters of a line.</summary>
    internal const int LongestLine = 16_384;

    /// <summary>What UTF-8 has in place of bytes that mean nothing.</summary>
    internal const char DamagedCharacter = '\uFFFD';

    private static readonly char[] _blanks = [' ', '\t', '\r', '\f'];

    /// <summary>Returns the lines with a keyword. Empty lines and comments are left out.</summary>
    /// <param name="path">The file, for the exception.</param>
    /// <param name="text">Its text.</param>
    /// <exception cref="ConfigException">It is no text, or a line is too long.</exception>
    internal static IReadOnlyList<ConfigLine> Lines(string path, string text)
    {
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            throw new ConfigException(
                ConfigProblem.Unreadable,
                path,
                0,
                "it has a zero byte, so it is no text in UTF-8"
            );
        }
        List<ConfigLine> lines = [];
        var number = 0;
        // Windows programs can put a mark in front.
        foreach (var range in text.AsSpan().TrimStart('\uFEFF').Split('\n'))
        {
            number++;
            var line = text.AsSpan().TrimStart('\uFEFF')[range];
            if (line.Length > LongestLine)
            {
                throw new ConfigException(
                    ConfigProblem.TooMuch,
                    path,
                    number,
                    "the line is too long"
                );
            }
            line = line.Trim(_blanks);
            if (!line.IsEmpty && line[0] != '#')
            {
                lines.Add(Split(number, line));
            }
        }
        return lines;
    }

    /// <summary>
    /// Splits a value at its blanks. Quotation marks of both kinds hold blanks together; a backslash counts
    /// only in front of a quotation mark, a backslash, or a blank outside quotation marks. A word that starts
    /// with <c>#</c> begins a comment.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The words, or null when a quotation mark has no end or a byte is no UTF-8.</returns>
    internal static IReadOnlyList<string>? Words(string value)
    {
        if (value.Contains(DamagedCharacter, StringComparison.Ordinal))
        {
            return null;
        }
        List<string> words = [];
        var at = 0;
        while (true)
        {
            while (at < value.Length && _blanks.Contains(value[at]))
            {
                at++;
            }
            if (at == value.Length || value[at] == '#')
            {
                return words;
            }
            if (Word(value, ref at) is not { } word)
            {
                return null;
            }
            words.Add(word);
        }
    }

    private static string? Word(string value, ref int at)
    {
        var word = new StringBuilder();
        char? quote = null;
        for (; at < value.Length; at++)
        {
            var letter = value[at];
            if (letter == '\\' && at + 1 < value.Length && IsEscaped(value[at + 1], quote))
            {
                word.Append(value[++at]);
            }
            else if (letter == quote)
            {
                quote = null;
            }
            else if (quote is null && letter is '"' or '\'')
            {
                quote = letter;
            }
            else if (quote is null && _blanks.Contains(letter))
            {
                break;
            }
            else
            {
                word.Append(letter);
            }
        }
        return quote is null ? word.ToString() : null;
    }

    private static bool IsEscaped(char next, char? quote) =>
        next is '"' or '\'' or '\\' || (next == ' ' && quote is null);

    /// <summary>One <c>=</c> can stand between the keyword and its value.</summary>
    private static ConfigLine Split(int number, ReadOnlySpan<char> line)
    {
        int end;
        string keyword;
        if (line[0] == '"' && line[1..].IndexOf('"') is var close and >= 0)
        {
            keyword = line.Slice(1, close).ToString();
            end = close + 2;
        }
        else
        {
            end = line.IndexOfAny(" \t\r\f=");
            end = end < 0 ? line.Length : end;
            keyword = line[..end].ToString();
        }
        var value = line[end..].TrimStart(_blanks);
        if (!value.IsEmpty && value[0] == '=')
        {
            value = value[1..].TrimStart(_blanks);
        }
        return new ConfigLine(number, keyword, value.ToString());
    }
}
