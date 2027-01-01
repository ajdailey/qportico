namespace QPortico.Core.Ssh.Config;

/// <summary>Where a setting stands.</summary>
/// <param name="Path">The file, as it is; clean it before it is shown.</param>
/// <param name="Line">The number of the line.</param>
/// <param name="IsSystem">Whether it comes from the computer's file or one that it includes.</param>
public sealed record ConfigSource(string Path, int Line, bool IsSystem);

/// <summary>A setting and where it stands.</summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <param name="Value">The value.</param>
/// <param name="Source">The line it comes from.</param>
public sealed record ConfigValue<T>(T Value, ConfigSource Source)
{
    /// <summary>Returns the place only, since a command or variable can hold a secret.</summary>
    public override string ToString() => $"{typeof(T).Name} from line {Source.Line}";
}

/// <summary>A line that counts for the host.</summary>
/// <param name="Keyword">Its keyword.</param>
/// <param name="Value">What follows, as written.</param>
/// <param name="Source">Where it stands.</param>
/// <param name="Stamp">Stands for the content of the file.</param>
internal sealed record ConfigEntry(
    ConfigKeyword Keyword,
    string Value,
    ConfigSource Source,
    string Stamp
)
{
    /// <summary>The words of the value.</summary>
    /// <exception cref="ConfigException">There are none, or a quotation mark has no end.</exception>
    internal IReadOnlyList<string> Words() =>
        ConfigText.Words(Value) is { Count: > 0 } words && !words.Any(word => word.Length == 0)
            ? words
            : throw Damaged("a value is missing or damaged");

    /// <summary>The only word of the value.</summary>
    /// <exception cref="ConfigException">There is none, or more than one.</exception>
    internal string Word() => Words() is [var word] ? word : throw Damaged("it has several values");

    /// <summary>The value as a switch.</summary>
    /// <exception cref="ConfigException">It is neither yes nor no.</exception>
    internal bool IsOn() =>
        Flag(Word()) ?? throw Damaged("the value is neither \"yes\" nor \"no\"");

    /// <summary>Reads a switch in any case; null for another word.</summary>
    internal static bool? Flag(string word) =>
        word.ToUpperInvariant() switch
        {
            "YES" or "TRUE" => true,
            "NO" or "FALSE" => false,
            _ => null,
        };

    /// <summary>
    /// The whole line, for a command. OpenSSH takes more than one <c>=</c> away in front of it.
    /// </summary>
    /// <exception cref="ConfigException">It is empty or damaged.</exception>
    internal string Line() =>
        Value.TrimStart(' ', '\t', '=') is { Length: > 0 } line
        && !line.Contains(ConfigText.DamagedCharacter, StringComparison.Ordinal)
            ? line
            : throw Damaged("the command is missing or damaged");

    /// <summary>Whether the value is <c>none</c>, which turns a setting off.</summary>
    internal bool IsNone() => ConfigText.Words(Value) is [var word] && IsNoneWord(word);

    /// <summary>Whether a word is <c>none</c>, in any case.</summary>
    internal static bool IsNoneWord(string word) =>
        word.Equals("none", StringComparison.OrdinalIgnoreCase);

    /// <summary>Makes a note that the line has no effect.</summary>
    internal ConfigNote Note(ConfigNoteKind kind, bool forUser = true) =>
        ConfigNote.About(kind, Keyword.Name, Source, Stamp, forUser);

    internal ConfigException Damaged(string reason) =>
        new(ConfigProblem.Damaged, Source.Path, Source.Line, $"{Keyword.Name}: {reason}");
}
