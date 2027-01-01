using QPortico.App.Hosts;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Connection;

/// <summary>What keeps an attempt from starting.</summary>
public enum PlanProblem
{
    /// <summary>A configuration file cannot be used; <see cref="PlanException.Config"/> says why.</summary>
    Config,

    /// <summary>The configuration says not to connect; <see cref="PlanException.Text"/> has its words.</summary>
    Refused,

    /// <summary>The command cannot run; <see cref="PlanException.Command"/> says why.</summary>
    CommandLine,

    /// <summary>
    /// The user did not want to connect without the lines of <see cref="PlanException.Doubt"/>.
    /// </summary>
    NotAllowed,

    /// <summary>The entry of the saved host is damaged; <see cref="PlanException.Flaws"/> says where.</summary>
    SavedHost,
}

/// <summary>
/// The configuration files allow no attempt. Nothing was connected. The message is for the log, in English and without a
/// value of the file.
/// </summary>
/// <param name="problem">What is wrong.</param>
/// <param name="message">The message.</param>
/// <param name="cause">The failure behind it.</param>
public sealed class PlanException(PlanProblem problem, string message, Exception? cause = null)
    : Exception(message, cause)
{
    internal PlanException(ConfigException cause)
        : this(PlanProblem.Config, cause.Message, cause) =>
        (Config, Path, Line) = (cause.Problem, cause.Path, cause.Line);

    /// <summary>What is wrong.</summary>
    public PlanProblem Problem { get; } = problem;

    /// <summary>What is wrong with the file, for <see cref="PlanProblem.Config"/>.</summary>
    public ConfigProblem? Config { get; }

    /// <summary>What is wrong with the command, for <see cref="PlanProblem.CommandLine"/>.</summary>
    public ProxyCommandProblem? Command { get; init; }

    /// <summary>The file, as it is; clean it before it is shown. Null when no single line is the reason.</summary>
    public string? Path { get; init; }

    /// <summary>The number of the line; 0 for the whole file.</summary>
    public int Line { get; init; }

    /// <summary>The lines without an effect, for <see cref="PlanProblem.NotAllowed"/>.</summary>
    public RouteDoubt? Doubt { get; init; }

    /// <summary>What is wrong with the entry, for <see cref="PlanProblem.SavedHost"/>.</summary>
    public HostFlaws Flaws { get; init; }

    /// <summary>The words of the file, for <see cref="PlanProblem.Refused"/>; anyone can have written them.</summary>
    public string? Text { get; init; }
}
