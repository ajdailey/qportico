using System.Net;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;

namespace QPortico.App.Connection;

/// <summary>What sessions need from the launcher.</summary>
/// <param name="Ssh">Opens SSH connections.</param>
/// <param name="Terminals">Creates emulators.</param>
/// <param name="Home">The user's home folder.</param>
/// <param name="LocalUser">The user's name on this computer.</param>
/// <param name="Environment">
/// The environment, with names compared as the system does. It can hold secrets: never log it.
/// </param>
public sealed record SessionServices(
    ISshConnector Ssh,
    ITerminalEmulatorFactory Terminals,
    string Home,
    string LocalUser,
    IReadOnlyDictionary<string, string> Environment
)
{
    /// <summary>What the tunnels of a session allow.</summary>
    public SshTunnelLimits Tunnels { get; init; } = new();

    /// <summary>
    /// The folder with the computer's own <c>ssh_config</c> and known hosts; null, the default, reads neither.
    /// </summary>
    public string? ComputerFolder { get; init; }

    /// <summary>The name of this computer.</summary>
    public string MachineName { get; init; } = "";

    /// <summary>The user's number, where the system has one.</summary>
    public uint? UserNumber { get; init; }

    /// <inheritdoc cref="ConfigQuery.Addresses"/>
    public Func<IReadOnlyList<IPAddress>> Addresses { get; init; } = () => [];

    /// <summary>Finds a saved host by its id, as the list has it now. Callable from any thread.</summary>
    public Func<string, SavedTarget?> SavedHosts { get; init; } = _ => null;

    /// <summary>Makes the reader of the configuration files, one for each reading.</summary>
    public Func<OsTraits, IConfigFiles> ConfigFiles { get; init; } = os => new ConfigFiles(os);
}
