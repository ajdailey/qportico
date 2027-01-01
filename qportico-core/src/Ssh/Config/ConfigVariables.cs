namespace QPortico.Core.Ssh.Config;

/// <summary>Reads <c>SetEnv</c> and <c>SendEnv</c>.</summary>
/// <param name="query">Has the environment.</param>
/// <param name="reader">Has the lines.</param>
/// <param name="tokens">Fills in the values of <c>SetEnv</c>.</param>
internal sealed class ConfigVariables(ConfigQuery query, ConfigReader reader, ConfigTokens tokens)
{
    /// <summary>Returns the variables; one that is set counts before one that is sent.</summary>
    /// <exception cref="ConfigException">A line is damaged, or there are too many.</exception>
    internal IReadOnlyList<SshVariable> Read()
    {
        List<SshVariable> all = [];
        if (reader.First("SetEnv") is { } set)
        {
            foreach (var word in set.Words())
            {
                Add(all, Set(set, word), set);
            }
        }
        Send(all);
        return all;
    }

    private SshVariable Set(ConfigEntry entry, string word)
    {
        var mark = word.IndexOf('=', StringComparison.Ordinal);
        if (mark > 0)
        {
            var value = ConfigValues.Filled(entry, word[(mark + 1)..], tokens, ConfigTokens.OfMost);
            try
            {
                return new SshVariable(word[..mark], value);
            }
            catch (ArgumentException)
            {
                // The exception below names the line; this one could hold the name only.
            }
        }
        throw entry.Damaged("it is no variable with a value");
    }

    private void Send(List<SshVariable> all)
    {
        List<(string Pattern, ConfigEntry Entry)> patterns = [];
        foreach (var entry in reader.Entries.GetValueOrDefault("SendEnv", []))
        {
            foreach (var word in entry.Words())
            {
                if (word.Contains('=', StringComparison.Ordinal))
                {
                    throw entry.Damaged("it is no name of a variable");
                }
                if (word.StartsWith('-'))
                {
                    patterns.RemoveAll(each => reader.Matches(word[1..], each.Pattern, entry));
                }
                else if (word.All(letter => letter is '*' or '?'))
                {
                    // It would send every variable, passwords and tokens among them.
                    reader.Add(entry.Note(ConfigNoteKind.NotUsed));
                }
                else
                {
                    patterns.Add((word, entry));
                }
            }
        }
        foreach (
            var (name, value) in query.Environment.OrderBy(each => each.Key, StringComparer.Ordinal)
        )
        {
            var chosen = patterns.Find(each => reader.Matches(each.Pattern, name, each.Entry));
            if (chosen.Entry is not null && Checked(name, value) is { } variable)
            {
                Add(all, variable, chosen.Entry);
            }
        }
    }

    /// <summary>A variable no host takes is left out, such as a locale of macOS or one with a line end.</summary>
    private static SshVariable? Checked(string name, string value)
    {
        try
        {
            return new SshVariable(name, value);
        }
        catch (ArgumentException)
        {
            // The user named a pattern, not this variable, so nothing is wrong with the file.
            return null;
        }
    }

    private static void Add(List<SshVariable> all, SshVariable variable, ConfigEntry entry)
    {
        if (all.Exists(each => each.Name == variable.Name))
        {
            return;
        }
        if (all.Count == SshTarget.MostVariables)
        {
            throw new ConfigException(
                ConfigProblem.TooMuch,
                entry.Source.Path,
                entry.Source.Line,
                "there are too many variables"
            );
        }
        all.Add(variable);
    }
}
