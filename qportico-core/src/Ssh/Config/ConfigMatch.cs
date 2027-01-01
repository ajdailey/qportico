using System.Net;
using System.Text;

namespace QPortico.Core.Ssh.Config;

/// <summary>What the conditions of a line are compared with.</summary>
/// <param name="Host">The host as known so far.</param>
/// <param name="User">The user name as known so far.</param>
/// <param name="Tag">The tag set so far; can be empty.</param>
/// <param name="IsFinal">Whether the files are read for the second time.</param>
internal readonly record struct ConfigState(string Host, string User, string Tag, bool IsFinal);

/// <summary>What a <c>Match</c> line gives.</summary>
/// <param name="Applies">Whether its block counts.</param>
/// <param name="WantsFinal">Whether the files are to be read a second time.</param>
/// <param name="Skipped">
/// Set when the block does not count only because of a condition that is never tried.
/// </param>
internal readonly record struct ConfigMatchResult(
    bool Applies,
    bool WantsFinal,
    ConfigNoteKind? Skipped
);

/// <summary>Decides whether a <c>Host</c> or <c>Match</c> block counts.</summary>
/// <param name="query">The host and this computer.</param>
internal sealed class ConfigMatch(ConfigQuery query)
{
    /// <summary>The most comparisons in patterns, for all lines.</summary>
    internal const long MostSteps = 10_000_000;

    // One budget for the whole reading; HostPattern stops at its own bound, which is higher.
    private long _steps;

    private IReadOnlyList<IPAddress>? _addresses;

    /// <summary>Whether the comparisons went over their bound, so that no answer counts.</summary>
    internal bool IsSpent => _steps > MostSteps;

    /// <summary>Compares the patterns of a <c>Host</c> line.</summary>
    /// <param name="patterns">Its words.</param>
    /// <param name="host">The typed name; the real one when the files are read again.</param>
    internal bool Host(IReadOnlyList<string> patterns, string host)
    {
        var name = Encoding.UTF8.GetBytes(host);
        var found = false;
        foreach (var pattern in patterns)
        {
            var excludes = pattern.StartsWith('!');
            if (Matches(excludes ? pattern[1..] : pattern, name))
            {
                if (excludes)
                {
                    return false;
                }
                found = true;
            }
        }
        return found;
    }

    /// <summary>Compares a text with a list of patterns that commas separate.</summary>
    /// <param name="patterns">The list.</param>
    /// <param name="text">The text.</param>
    /// <param name="exactCase">Whether the case of ASCII letters counts.</param>
    internal bool List(string patterns, string text, bool exactCase)
    {
        if (patterns.Length == 0)
        {
            return text.Length == 0;
        }
        var name = Encoding.UTF8.GetBytes(text);
        if (!exactCase)
        {
            foreach (ref var letter in name.AsSpan())
            {
                letter = HostPattern.Lower(letter);
            }
        }
        Spend(patterns.Length);
        return !IsSpent
            && HostPattern.MatchesList(
                Encoding.UTF8.GetBytes(patterns),
                name,
                ref _steps,
                exactCase
            );
    }

    /// <summary>Tries the conditions of a <c>Match</c> line.</summary>
    /// <param name="words">Its words.</param>
    /// <param name="state">What is known so far.</param>
    /// <returns>Null when the line is damaged.</returns>
    internal ConfigMatchResult? Match(IReadOnlyList<string> words, ConfigState state)
    {
        var applies = true;
        var wantsFinal = false;
        ConfigNoteKind? skipped = null;
        for (var at = 0; at < words.Count; at++)
        {
            var excludes = words[at].StartsWith('!');
            var name = excludes ? words[at][1..] : words[at];
            string? argument = null;
            if (name.IndexOf('=', StringComparison.Ordinal) is var mark and > 0)
            {
                (name, argument) = (name[..mark], name[(mark + 1)..]);
            }
            name = name.ToLowerInvariant();
            if (name is "all" or "canonical" or "final")
            {
                if (argument is not null)
                {
                    return null;
                }
                if (name == "all")
                {
                    // It ends the line. The manual page wants it alone or behind one of the other two, but
                    // OpenSSH takes it behind any condition.
                    if (excludes || at != words.Count - 1)
                    {
                        return null;
                    }
                    continue;
                }
                wantsFinal |= name == "final" && !excludes;
                // OpenSSH matches both in the second reading, also when no name was made canonical.
                applies &= state.IsFinal != excludes;
                continue;
            }
            argument ??= ++at < words.Count ? words[at] : null;
            if (argument is null)
            {
                return null;
            }
            if (name is "exec" or "version")
            {
                // The command counts for more: it is what the user has to know.
                skipped =
                    name == "exec"
                        ? ConfigNoteKind.MatchCommand
                        : skipped ?? ConfigNoteKind.MatchVersion;
                continue;
            }
            if (Holds(name, argument, state) is not { } holds)
            {
                return null;
            }
            applies &= holds != excludes;
        }
        return words.Count == 0
            ? null
            : new ConfigMatchResult(
                applies && skipped is null,
                wantsFinal,
                applies ? skipped : null
            );
    }

    /// <summary>Tries one condition; null when there is no such one or its value is damaged.</summary>
    private bool? Holds(string name, string argument, ConfigState state) =>
        name switch
        {
            "host" => List(argument, state.Host, exactCase: false),
            "originalhost" => List(argument, query.Host, exactCase: false),
            "user" => List(argument, state.User, exactCase: true),
            "localuser" => List(argument, query.LocalUser, exactCase: true),
            "tagged" => List(argument, state.Tag, exactCase: true),
            // A session of the program is a shell without a command.
            "sessiontype" => List(argument, "shell", exactCase: true),
            "command" => List(argument, "", exactCase: true),
            "localnetwork" => IsHere(argument),
            _ => null,
        };

    private bool? IsHere(string networks)
    {
        var found = false;
        foreach (var part in networks.Split(','))
        {
            if (!IPNetwork.TryParse(part, out var network))
            {
                return null;
            }
            _addresses ??= query.Addresses();
            Spend(_addresses.Count);
            found |= _addresses.Any(network.Contains);
        }
        return found;
    }

    private bool Matches(string pattern, ReadOnlySpan<byte> name)
    {
        Spend(pattern.Length);
        return !IsSpent
            && HostPattern.Matches(
                Encoding.UTF8.GetBytes(pattern),
                name,
                ref _steps,
                exactCase: true
            );
    }

    /// <summary>Counts work besides the comparisons, so that empty names cost something too.</summary>
    private void Spend(int work) => _steps += work + 1;
}
