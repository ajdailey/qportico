using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.App.Connection;

/// <summary>Makes the route to a host from its <c>ProxyCommand</c>. Reads the file system, and starts nothing.</summary>
/// <param name="services">The home folder, in which the program starts, and its environment.</param>
/// <param name="os">Finds the program.</param>
internal sealed class CommandRoute(SessionServices services, OsTraits os)
{
    /// <summary>Makes the route.</summary>
    /// <param name="command">The line.</param>
    /// <param name="target">The host it connects to.</param>
    /// <param name="typed">The name of the host before the configuration file changed it.</param>
    /// <exception cref="PlanException">The program cannot start.</exception>
    internal SshProgram Build(ConfigValue<string> command, SshTarget target, string typed)
    {
        try
        {
            var words = ProxyCommandLine.Read(
                command.Value,
                target,
                typed,
                services.Home,
                os.HasBackslashPaths
            );
            var folders = services.Environment.GetValueOrDefault("PATH");
            var path = os.FindProgram(words[0], folders, out var isBatch)
                ?? throw new ProxyCommandException(
                    isBatch ? ProxyCommandProblem.BatchFile : ProxyCommandProblem.NotFound
                );
            return new SshProgram(path, [.. words.Skip(1)])
            {
                Folder = services.Home,
                Environment = services.Environment,
                Line = command.Value,
                Source = command.Source,
            };
        }
        catch (ProxyCommandException e)
        {
            throw new PlanException(
                PlanProblem.CommandLine,
                $"{ConfigPaths.Shown(command.Source)}: {e.Message}",
                e
            )
            {
                Command = e.Problem,
                Path = command.Source.Path,
                Line = command.Source.Line,
            };
        }
    }
}
