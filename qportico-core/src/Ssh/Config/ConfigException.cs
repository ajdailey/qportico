using QPortico.Core.Util;

namespace QPortico.Core.Ssh.Config;

/// <summary>Why a configuration file ends the attempt to connect.</summary>
public enum ConfigProblem
{
    /// <summary>A line or a value that counts for the host cannot be understood.</summary>
    Damaged,

    /// <summary>The file exists and cannot be read, is no file or no text.</summary>
    Unreadable,

    /// <summary>The file belongs to another account.</summary>
    ForeignOwner,

    /// <summary>Other accounts may write the file.</summary>
    OtherWriters,

    /// <summary>A file, line, list or nesting is over its bound.</summary>
    TooMuch,
}

/// <summary>
/// A configuration file cannot be used. Nothing connects then: going on without a line could leave out the
/// jump host or a stricter check. The message has no value from the file.
/// </summary>
public sealed class ConfigException : Exception
{
    private const int _longestShown = 300;

    /// <summary>Creates it.</summary>
    /// <param name="problem">What is wrong.</param>
    /// <param name="path">The file.</param>
    /// <param name="line">The number of the line; 0 for the whole file.</param>
    /// <param name="reason">A few English words for the log.</param>
    /// <param name="cause">The failure behind it.</param>
    public ConfigException(
        ConfigProblem problem,
        string path,
        int line,
        string reason,
        Exception? cause = null
    )
        : base(Describe(path, line, reason), cause)
    {
        Problem = problem;
        Path = path;
        Line = line;
    }

    /// <summary>What is wrong.</summary>
    public ConfigProblem Problem { get; }

    /// <summary>The file, as it is; clean it before it is shown.</summary>
    public string Path { get; }

    /// <summary>The number of the line; 0 for the whole file.</summary>
    public int Line { get; }

    private static string Describe(string path, int line, string reason)
    {
        var shown = HostText.Clean(path, new(_longestShown, Replacement: '_'));
        // The text of a system's exception can have the path in it.
        reason = HostText.Clean(reason, new(_longestShown, Replacement: '_'));
        return line == 0 ? $"{shown}: {reason}" : $"{shown}, line {line}: {reason}";
    }
}
