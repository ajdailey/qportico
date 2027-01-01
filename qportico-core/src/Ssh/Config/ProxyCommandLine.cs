using System.Globalization;
using System.Text;

namespace QPortico.Core.Ssh.Config;

/// <summary>
/// Splits the line of a <c>ProxyCommand</c> into a program and its arguments, as no shell runs it. A line that a
/// shell would read in another way is refused, except that <c>[</c> stays as it is.
/// </summary>
/// <remarks>
/// <para>Blanks and tabs separate words. Nothing counts between single quotes.</para>
/// <para>
/// Between double quotes, a backslash counts in front of <c>"</c>, <c>\</c>, <c>$</c> and <c>`</c>. Outside quotes it
/// makes the next character an ordinary one. Where paths have backslashes, it is always an ordinary one itself.
/// </para>
/// <para>
/// Refused are, outside quotes, <c>| &amp; ; &lt; &gt; ( ) { } * ?</c>, <c>#</c> at the start of a word, <c>~</c> there and
/// after <c>=</c> or <c>:</c>, and, where paths have backslashes, <c>^</c>. <c>$</c> and <c>`</c> are refused between
/// double quotes too.
/// </para>
/// <para>
/// <c>~/</c> at the start of a word is the home folder, and so is <c>~\</c> where paths have backslashes.
/// </para>
/// </remarks>
public static class ProxyCommandLine
{
    /// <summary>The most characters of a line, as written and filled in: the user has to be able to read it.</summary>
    public const int Longest = 4096;

    private const string _signs = "|&;<>(){}*?";
    private const string _hostSigns = ".-_:";
    private const string _userSigns = ".-_@+";

    /// <summary>Returns the program and its arguments with the tokens filled in.</summary>
    /// <param name="line">The line.</param>
    /// <param name="target">Gives <c>%h</c>, <c>%p</c> and <c>%r</c>.</param>
    /// <param name="name">The host as typed, <c>%n</c>.</param>
    /// <param name="home">The user's home folder.</param>
    /// <param name="hasBackslashPaths">Whether paths have backslashes, as on Windows.</param>
    /// <exception cref="ProxyCommandException">It cannot run.</exception>
    public static IReadOnlyList<string> Read(
        string line,
        SshTarget target,
        string name,
        string home,
        bool hasBackslashPaths
    )
    {
        // A percent sign in the name of the folder is no token.
        var words = Split(
            line,
            home.Replace("%", "%%", StringComparison.Ordinal),
            hasBackslashPaths
        );
        if (words is not [{ Length: > 0 } program, ..] || Fill(program, null, name) is not { } path)
        {
            throw new ProxyCommandException(ProxyCommandProblem.NoProgram);
        }
        string[] filled = [path, .. words.Skip(1).Select(word => Fill(word, target, name)!)];
        return filled.Sum(word => word.Length + 1) - 1 <= Longest
            ? filled
            : throw new ProxyCommandException(ProxyCommandProblem.TooLong);
    }

    /// <summary>Splits a line into words, which still have their tokens.</summary>
    /// <exception cref="ProxyCommandException">It is damaged, or needs a shell.</exception>
    internal static List<string> Split(string line, string home, bool hasBackslashPaths)
    {
        if (line.Length > Longest)
        {
            throw new ProxyCommandException(ProxyCommandProblem.TooLong);
        }
        if (
            line.EnumerateRunes()
                .Any(rune =>
                    rune == Rune.ReplacementChar || (Rune.IsControl(rune) && rune.Value != '\t')
                )
        )
        {
            // The replacement also stands for half a pair of surrogates, which no program gets as it is.
            throw new ProxyCommandException(ProxyCommandProblem.Damaged);
        }
        List<string> words = [];
        // Null between two words: an empty word is one too.
        StringBuilder? word = null;
        char? quote = null;
        for (var at = 0; at < line.Length; at++)
        {
            var letter = line[at];
            if (quote == '\'')
            {
                Take(letter);
            }
            else if (letter == '\\' && !hasBackslashPaths)
            {
                if (++at == line.Length)
                {
                    throw new ProxyCommandException(ProxyCommandProblem.Unfinished);
                }
                word ??= new();
                if (quote == '"' && line[at] is not ('"' or '\\' or '$' or '`'))
                {
                    word.Append('\\');
                }
                word.Append(line[at]);
            }
            else if (
                quote is null
                && word is null
                && line.AsSpan(at) is ['~', var next, ..]
                && IsSeparator(next)
            )
            {
                word = new(home.AsSpan().TrimEnd(hasBackslashPaths ? "/\\" : "/").ToString());
            }
            else if (letter is '$' or '`' || (quote is null && IsForShell(line, at, word is null)))
            {
                throw new ProxyCommandException(ProxyCommandProblem.NeedsShell);
            }
            else if (quote is null && letter == '^' && hasBackslashPaths)
            {
                throw new ProxyCommandException(ProxyCommandProblem.NeedsShell);
            }
            else if (quote is null && letter is ' ' or '\t')
            {
                Close();
            }
            else if (quote == '"')
            {
                Take(letter);
            }
            else if (letter is '\'' or '"')
            {
                quote = letter;
                word ??= new();
            }
            else
            {
                (word ??= new()).Append(letter);
            }
        }
        if (quote is not null)
        {
            throw new ProxyCommandException(ProxyCommandProblem.Unfinished);
        }
        Close();
        return words;

        bool IsSeparator(char letter) => letter == '/' || (letter == '\\' && hasBackslashPaths);

        void Take(char letter)
        {
            if (letter == quote)
            {
                quote = null;
            }
            else
            {
                word!.Append(letter);
            }
        }

        void Close()
        {
            if (word is not null)
            {
                words.Add(word.ToString());
                word = null;
            }
        }
    }

    private static bool IsForShell(string line, int at, bool startsWord) =>
        line[at] switch
        {
            '#' => startsWord,
            '~' => startsWord || line[at - 1] is '=' or ':',
            var letter => _signs.Contains(letter, StringComparison.Ordinal),
        };

    /// <summary>Fills in the tokens of a word. What comes in is not read again.</summary>
    /// <param name="word">The word.</param>
    /// <param name="target">The host; null for the program, whose name no host may choose.</param>
    /// <param name="name">The host as typed.</param>
    /// <returns>The word; null when the program has a token.</returns>
    private static string? Fill(string word, SshTarget? target, string name)
    {
        var full = new StringBuilder();
        for (var at = 0; at < word.Length; at++)
        {
            if (word[at] != '%')
            {
                full.Append(word[at]);
                continue;
            }
            var letter = ++at < word.Length ? word[at] : ' ';
            if (letter == '%')
            {
                full.Append('%');
                continue;
            }
            if (!ConfigTokens.OfProxy.Contains(letter, StringComparison.Ordinal))
            {
                throw new ProxyCommandException(ProxyCommandProblem.Damaged);
            }
            if (target is null)
            {
                return null;
            }
            full.Append(
                letter switch
                {
                    'h' => Safe(target.Host, _hostSigns, "_:"),
                    'n' => Safe(name, _hostSigns, "_:"),
                    'r' => SafeUser(target.User, word),
                    _ => target.Port.ToString(CultureInfo.InvariantCulture),
                }
            );
            if (full.Length > Longest)
            {
                throw new ProxyCommandException(ProxyCommandProblem.TooLong);
            }
        }
        return full.ToString();
    }

    /// <summary>
    /// Takes <c>DOMAIN\name</c> too, but not in a script: there <c>echo</c> and <c>$'...'</c> make other signs of
    /// <c>\n</c> or <c>\0073</c>. The backslash stands between two letters or digits, so that it cannot cancel the meaning
    /// of a sign after the value, for example of a quotation mark.
    /// </summary>
    /// <param name="value">The user.</param>
    /// <param name="word">The word that has the token. One with a blank is a script.</param>
    private static string SafeUser(string value, string word)
    {
        var at = value.IndexOf('\\', StringComparison.Ordinal);
        if (at < 0)
        {
            return Safe(value, _userSigns, "_");
        }
        var domain = Safe(value[..at], _userSigns, "_");
        _ = Safe(value[(at + 1)..], _userSigns, "");
        return char.IsAsciiLetterOrDigit(domain[^1]) && !word.Any(char.IsWhiteSpace)
            ? value
            : throw new ProxyCommandException(ProxyCommandProblem.UnsafeValue);
    }

    /// <summary>
    /// Refuses more than a program needs, because the program can be a shell, here or on another host: the value is
    /// then a part of its script. Windows makes quotation marks of some letters outside ASCII for older programs.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="signs">What it can have besides letters and digits.</param>
    /// <param name="starts">What it can start with besides them. Others can make it an option or a path.</param>
    private static string Safe(string value, string signs, string starts) =>
        value.Any(char.IsAsciiLetterOrDigit)
        && IsOneOf(value[0], starts)
        && value.All(each => IsOneOf(each, signs))
            ? value
            : throw new ProxyCommandException(ProxyCommandProblem.UnsafeValue);

    private static bool IsOneOf(char letter, string signs) =>
        char.IsAsciiLetterOrDigit(letter) || signs.Contains(letter, StringComparison.Ordinal);
}
