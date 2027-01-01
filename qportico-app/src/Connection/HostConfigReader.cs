using Microsoft.Extensions.Logging;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.App.Connection;

/// <summary>Reads the SSH configuration files of the user and the computer. Call it on a worker.</summary>
/// <param name="services">The user, this computer and the reader of the files.</param>
/// <param name="os">The operating system's values.</param>
/// <param name="log">Gets what is left out.</param>
/// <param name="mask">Learns the names of the users.</param>
internal sealed class HostConfigReader(
    SessionServices services,
    OsTraits os,
    ILogger log,
    UserNameMask mask
)
{
    /// <summary>The paths of the user's folder.</summary>
    internal ConfigPaths Paths { get; } = new(services.Home, os, log);

    /// <summary>
    /// The folder of the computer's files. Null also for a system that does not say: a relative path would read the
    /// current folder.
    /// </summary>
    internal string? Computer { get; } =
        Path.IsPathFullyQualified(services.ComputerFolder ?? "") ? services.ComputerFolder : null;

    /// <summary>Reads what the files say about a host.</summary>
    /// <param name="host">The host, with the user and port that are stated before the files.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <exception cref="ConfigException">A file cannot be used.</exception>
    internal Task<HostConfig> ReadAsync(Destination host, CancellationToken cancel) =>
        HostConfig.ReadAsync(Query(host), services.ConfigFiles(os), cancel);

    /// <summary>Reads the names of the user's file.</summary>
    /// <param name="cancel">Ends the reading.</param>
    /// <exception cref="ConfigException">A file cannot be used.</exception>
    internal Task<ConfigNames> NamesAsync(CancellationToken cancel) =>
        ConfigNames.ReadAsync(Query(new Destination("", null)), services.ConfigFiles(os), cancel);

    private ConfigQuery Query(Destination host) =>
        new(host.Host, services.Home, services.LocalUser)
        {
            User = host.User,
            Port = host.Port,
            UserFile = Paths.UserFile,
            SystemFile = Computer is null ? null : Path.Combine(Computer, "ssh_config"),
            MachineName = services.MachineName,
            UserNumber = services.UserNumber,
            Environment = services.Environment,
            Addresses = services.Addresses,
            LogMask = mask,
            Os = os,
        };
}
