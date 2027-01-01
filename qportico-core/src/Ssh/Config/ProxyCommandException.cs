namespace QPortico.Core.Ssh.Config;

/// <summary>Why a <c>ProxyCommand</c> cannot run.</summary>
public enum ProxyCommandProblem
{
    /// <summary>It has a sign that only a shell acts on.</summary>
    NeedsShell,

    /// <summary>A quotation mark or a backslash has no end.</summary>
    Unfinished,

    /// <summary>It has a control character, or an unknown token.</summary>
    Damaged,

    /// <summary>It names no program, or names it with a token.</summary>
    NoProgram,

    /// <summary>
    /// The host or user has a character that a shell could act on, or starts with a sign.
    /// </summary>
    UnsafeValue,

    /// <summary>It is longer than <see cref="ProxyCommandLine.Longest"/>.</summary>
    TooLong,

    /// <summary>There is no such program.</summary>
    NotFound,

    /// <summary>The program is a script that <c>cmd.exe</c> runs, which parses the arguments again.</summary>
    BatchFile,
}

/// <summary>A <c>ProxyCommand</c> cannot run. The message has nothing of the line, which can hold a password.</summary>
/// <param name="problem">Why.</param>
public sealed class ProxyCommandException(ProxyCommandProblem problem)
    : Exception($"ProxyCommand: {problem}")
{
    /// <summary>Why.</summary>
    public ProxyCommandProblem Problem { get; } = problem;
}
