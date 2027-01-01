using QPortico.Core.Util.Os;
using QPortico.Ssh.Client.Agent.Platform;
using QPortico.Ssh.Client.Files;
using QPortico.Ssh.Client.Transport;

namespace QPortico.Ssh.Client.Agent;

/// <summary>Finds the user's agents (RFC 9987 Sec 6).</summary>
internal static class AgentEndpoint
{
    private const string _variable = "SSH_AUTH_SOCK";
    private const string _pipes = @"\\.\pipe\";

    /// <summary>The user's agents, as the program sees them.</summary>
    internal static IReadOnlyList<IAgentEndpoint> Find(OsTraits os, IClientLog log) =>
        Find(address: null, os, log);

    /// <summary>The agent at an address; the user's agents without one.</summary>
    /// <param name="address">See <see cref="Core.Ssh.SshAgentCredential.Address"/>; null for none.</param>
    /// <param name="os">Tells whether the agent is a pipe, and who answers on a socket.</param>
    /// <param name="log">Learns why the address is not used.</param>
    internal static IReadOnlyList<IAgentEndpoint> Find(
        string? address,
        OsTraits os,
        IClientLog log
    ) =>
        address is null
            ? Find(Environment.GetEnvironmentVariable, PageantPipes.List, os, log)
            : At(address, "the agent of the settings", os, log);

    /// <summary>
    /// Returns the agent the user's settings name. Without that on Windows: Pageant, which the user has
    /// started, and then the system's agent.
    /// </summary>
    /// <param name="environment">Reads an environment variable; null when unset.</param>
    /// <param name="pipes">Lists the names of all pipes; called only on Windows.</param>
    /// <param name="os">Tells whether the agent is a pipe, and who answers on a socket.</param>
    /// <param name="log">Learns why an address is not used.</param>
    /// <returns>The agents, in the order they are asked; empty without one.</returns>
    internal static IReadOnlyList<IAgentEndpoint> Find(
        Func<string, string?> environment,
        Func<IEnumerable<string>> pipes,
        OsTraits os,
        IClientLog log
    )
    {
        var address = environment(_variable);
        if (string.IsNullOrEmpty(address))
        {
            return os.SshAgentPipe is { } standard
                ? [.. OfWindows(standard, pipes, log).Select(pipe => new WindowsAgent(pipe))]
                : [];
        }
        return At(address, _variable, os, log);
    }

    private static IReadOnlyList<IAgentEndpoint> At(
        string address,
        string source,
        OsTraits os,
        IClientLog log
    )
    {
        if (os.SshAgentPipe is null)
        {
            if (address.StartsWith('/'))
            {
                return [new UnixAgent(address, os)];
            }
            // It would depend on the folder the program starts in.
            log.Information($"No agent: {source} is not a full path: {ShownText.Of(address)}");
            return [];
        }
        var path = address.Replace('/', '\\');
        var name = path.StartsWith(_pipes, StringComparison.OrdinalIgnoreCase)
            ? path[_pipes.Length..]
            : "";
        // Any other path could lead to another computer.
        if (name.Length == 0 || name.Contains('\\'))
        {
            log.Information(
                $"No agent: {source} is not a pipe of this computer: {ShownText.Of(address)}"
            );
            return [];
        }
        return [new WindowsAgent(name)];
    }

    /// <summary>
    /// Leaves the system's agent out only when Pageant runs and the list does not have it: the wait for a
    /// missing pipe would hold every login.
    /// </summary>
    private static IReadOnlyList<string> OfWindows(
        string standard,
        Func<IEnumerable<string>> pipes,
        IClientLog log
    )
    {
        try
        {
            string[] all = [.. pipes()];
            var found = PageantPipes.Of(all, Environment.UserName);
            return found.Count > 0 && !all.Contains(standard, StringComparer.OrdinalIgnoreCase)
                ? found
                : [.. found, standard];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Information($"Did not look for Pageant: {ShownText.Of(e.Message)}");
            return [standard];
        }
    }
}
