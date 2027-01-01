using Microsoft.Extensions.Logging;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.App.Connection;

/// <summary>
/// Decides how to reach a host. For each setting the first of these that states it wins, and a list counts whole: the
/// destination as typed, <c>~/.ssh/config</c>, the computer's own file, the defaults here. A saved host belongs between
/// the first two. No file can turn on agent forwarding, Kerberos, weak algorithms or a lesser check of the host's key:
/// nothing here sets them. Reads files, so call it on a worker.
/// </summary>
/// <param name="services">The user, this computer and the reader of the files.</param>
/// <param name="os">The operating system's values.</param>
/// <param name="log">Gets each line of the files that has no effect.</param>
/// <param name="mask">Learns the names of the users, for <paramref name="log"/> and the connection.</param>
internal sealed class TargetBuilder(
    SessionServices services,
    OsTraits os,
    ILogger log,
    UserNameMask mask
)
{
    /// <summary>The longest time to connect or between two checks. Timers do not take every longer one.</summary>
    internal static readonly TimeSpan LongestTime = TimeSpan.FromDays(1);

    private static readonly SshVariable _colors = new("COLORTERM", "truecolor");

    private readonly CommandRoute _command = new(services, os);
    private readonly ConfigPaths _paths = new(services.Home, os, log);

    /// <summary>Null also for a system that does not say: a relative path would read the current folder.</summary>
    private readonly string? _computer = Path.IsPathFullyQualified(services.ComputerFolder ?? "")
        ? services.ComputerFolder
        : null;

    /// <summary>Reads the files for a destination and for each jump host on the route.</summary>
    /// <param name="destination">The host as typed.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <exception cref="DirectoryNotFoundException">The home folder is not a full path.</exception>
    /// <exception cref="PlanException">The files allow no attempt.</exception>
    /// <exception cref="SshException">The route has a loop or too many hosts.</exception>
    internal async Task<HostPlan> BuildAsync(Destination destination, CancellationToken cancel)
    {
        if (!Path.IsPathFullyQualified(services.Home))
        {
            // A relative one would trust the host keys of whoever filled the current folder.
            throw new DirectoryNotFoundException("The user's home folder is not known.");
        }
        try
        {
            var notes = new NoteList();
            var config = await ReadAsync(destination, notes, cancel);
            var target = Target(destination, config.Host, config);
            var hosts = new SshRouteHosts(target.Address);
            hosts.Add(target);
            target = target with
            {
                Route = await RouteAsync(config, target, destination.Host, hosts, notes, cancel),
                Variables = Variables(config),
                StartCommand = Command(config),
                LogMask = mask,
            };
            Log(notes);
            return new HostPlan(target)
            {
                Tunnels = config.Forwards,
                Notes = [.. notes.All.Values],
                MoreNotes = notes.More,
                Doubt = RouteDoubt.Find(notes.All.Values, notes.MoreOfRoute, notes.Stamps),
            };
        }
        catch (ConfigException e)
        {
            throw new PlanException(e);
        }
    }

    private async Task<HostConfig> ReadAsync(
        Destination host,
        NoteList notes,
        CancellationToken cancel
    )
    {
        var query = new ConfigQuery(host.Host, services.Home, services.LocalUser)
        {
            User = host.User,
            Port = host.Port,
            UserFile = _paths.UserFile,
            SystemFile = _computer is null ? null : Path.Combine(_computer, "ssh_config"),
            MachineName = services.MachineName,
            UserNumber = services.UserNumber,
            Environment = services.Environment,
            Addresses = services.Addresses,
            LogMask = mask,
            Os = os,
        };
        var config = await HostConfig.ReadAsync(query, services.ConfigFiles(os), cancel);
        if (config.Refusal is { } refusal)
        {
            throw new PlanException(
                PlanProblem.Refused,
                $"{ConfigPaths.Shown(refusal.Source)}: RefuseConnection"
            )
            {
                Path = refusal.Source.Path,
                Line = refusal.Source.Line,
                Text = refusal.Value,
            };
        }
        notes.Add(config);
        return config;
    }

    /// <summary>
    /// Builds the route to a host. Each jump host has its own block, and gets nothing of the host behind it. Only the
    /// first one of a chain follows its own route, because the others are reached from the one before.
    /// </summary>
    /// <param name="config">The settings of the host at the end.</param>
    /// <param name="target">That host.</param>
    /// <param name="typed">Its name before the configuration file changed it.</param>
    /// <param name="hosts">The hosts so far; it ends a loop between blocks before the next one is read.</param>
    /// <param name="notes">Gets the lines without an effect.</param>
    /// <param name="cancel">Ends the reading.</param>
    /// <returns>Null for a direct connection.</returns>
    private async Task<SshRoute?> RouteAsync(
        HostConfig config,
        SshTarget target,
        string typed,
        SshRouteHosts hosts,
        NoteList notes,
        CancellationToken cancel
    )
    {
        if (config.ProxyCommand is { } command)
        {
            return _command.Build(command, target, typed);
        }
        if (config.Jumps is not { } jumps)
        {
            return null;
        }
        hosts.RequireRoom(jumps.Value.Count);
        SshRoute? route = null;
        for (var at = 0; at < jumps.Value.Count; at++)
        {
            mask.AddDestination(jumps.Value[at]);
            var host = JumpName.Parse(jumps.Value[at])
                ?? throw ConfigPaths.Damaged(jumps.Source, "ProxyJump: it names no host");
            var own = await ReadAsync(host, notes, cancel);
            var jump = Target(host, own.Host, own);
            hosts.Add(jump);
            route = new SshJump(
                jump with
                {
                    Route =
                        at == 0
                            ? await RouteAsync(own, jump, host.Host, hosts, notes, cancel)
                            : route,
                }
            );
        }
        return route;
    }

    /// <summary>Everything but the route, and what runs on the host.</summary>
    private SshTarget Target(Destination typed, string host, HostConfig config)
    {
        var usual = new SshTarget(host, "") { KnownHosts = [] };
        var user = typed.User ?? config.User ?? services.LocalUser;
        mask.AddUser(user);
        return new SshTarget(host, user, typed.Port ?? config.Port ?? SshTarget.DefaultPort)
        {
            Credentials = new LoginWays(services, os, _paths).For(config),
            Certificates = _paths.Usable(config.CertificateFiles),
            KnownHosts = _paths.All(config.UserKnownHosts, _paths.KnownHosts),
            SharedKnownHosts = _paths.All(
                config.GlobalKnownHosts,
                _computer is null
                    ? []
                    :
                    [
                        Path.Combine(_computer, "ssh_known_hosts"),
                        Path.Combine(_computer, "ssh_known_hosts2"),
                    ]
            ),
            RevokedKeys = config.RevokedHostKeys is { } revoked
                ? _paths.Resolve(revoked.Value, revoked.Source)
                : null,
            KeyName = config.HostKeyAlias,
            KnownHostsOnly = config.KnownHostsOnly ?? false,
            HashNames = config.HashKnownHosts ?? false,
            AddressFamily = config.AddressFamily,
            Timeout = Bounded(config.ConnectTimeout ?? usual.Timeout),
            KeepAlive = Bounded(config.KeepAlive ?? usual.KeepAlive),
            Tunnels = services.Tunnels,
        };
    }

    /// <summary>The terminal shows all colors, and a program on the host can only learn it from this variable.</summary>
    private static IReadOnlyList<SshVariable> Variables(HostConfig config) =>
        config.Variables.Count == SshTarget.MostVariables
        || config.Variables.Any(variable => variable.Name == _colors.Name)
            ? config.Variables
            : [.. config.Variables, _colors];

    private static string? Command(HostConfig config)
    {
        if (config.RemoteCommand is not { } command)
        {
            return null;
        }
        try
        {
            return new SshTarget("", "")
            {
                KnownHosts = [],
                StartCommand = command.Value,
            }.StartCommand;
        }
        catch (ArgumentException)
        {
            // Without the cause and the value: a command can hold a password.
            throw ConfigPaths.Damaged(
                command.Source,
                "RemoteCommand: it is blank, too long or has a control character"
            );
        }
    }

    private void Log(NoteList notes)
    {
        if (notes.More > 0)
        {
            log.LogInformation(
                "{Count} more lines of the configuration files have no effect",
                notes.More
            );
        }
        foreach (var note in notes.All.Values)
        {
            log.LogInformation(
                "{Source}: {Keyword} has no effect ({Kind})",
                ConfigPaths.Shown(note.Source),
                note.Keyword,
                note.Kind
            );
        }
    }

    private static TimeSpan Bounded(TimeSpan time) => time < LongestTime ? time : LongestTime;

    /// <summary>The lines without an effect. A block that counts for several hosts of the route gives each once.</summary>
    private sealed class NoteList
    {
        internal OrderedDictionary<ConfigSource, ConfigNote> All { get; } = [];

        internal int More { get; private set; }

        internal int MoreOfRoute { get; private set; }

        /// <summary>One for each host.</summary>
        internal List<string> Stamps { get; } = [];

        internal void Add(HostConfig config)
        {
            foreach (var note in config.Notes)
            {
                All.TryAdd(note.Source, note);
            }
            More += config.MoreNotes;
            MoreOfRoute += config.MoreRouteNotes;
            Stamps.Add(config.Stamp);
        }
    }
}
