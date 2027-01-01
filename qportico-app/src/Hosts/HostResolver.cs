using QPortico.App.Connection;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Hosts;

/// <summary>The sources of a setting. An earlier one wins.</summary>
public enum OriginKind
{
    /// <summary>The command line or the Connect window.</summary>
    Typed,

    /// <summary>The saved host.</summary>
    Host,

    /// <summary>Its group.</summary>
    Group,

    /// <summary>A line of the SSH configuration, of the user or the computer.</summary>
    Config,

    /// <summary>What the program uses when nothing states it.</summary>
    Default,
}

/// <summary>Where a setting comes from.</summary>
/// <param name="Kind">The source.</param>
/// <param name="Group">The name of the group, for <see cref="OriginKind.Group"/>.</param>
/// <param name="Line">The line, for <see cref="OriginKind.Config"/>.</param>
public sealed record Origin(OriginKind Kind, string? Group = null, ConfigSource? Line = null);

/// <summary>A setting and where it comes from.</summary>
/// <typeparam name="T">The type of the value.</typeparam>
/// <param name="Value">The value.</param>
/// <param name="Origin">Its source.</param>
public readonly record struct Setting<T>(T Value, Origin Origin);

/// <summary>
/// Decides which source gives a setting. The connection and the edit window both use it, so the window cannot show
/// another value than the connection has.
/// </summary>
/// <param name="typed">What the user typed; null for nothing.</param>
/// <param name="host">What the saved host states; null without one.</param>
/// <param name="group">Its group; null without one.</param>
public sealed class HostResolver(Destination? typed, HostSettings? host, HostGroup? group)
{
    /// <summary>
    /// The user stated before the configuration file, which can ask for it. Null when that file or the default gives it.
    /// </summary>
    public string? StatedUser => typed?.User ?? host?.User ?? group?.Settings.User;

    /// <summary>The port stated before the configuration file; null as for <see cref="StatedUser"/>.</summary>
    public int? StatedPort => typed?.Port ?? host?.Port ?? group?.Settings.Port;

    /// <summary>Returns the user name.</summary>
    /// <param name="config">What the files say, read with the stated user and port.</param>
    /// <param name="localUser">The user's name on this computer.</param>
    public Setting<string> User(HostConfig config, string localUser) =>
        First(typed?.User, host?.User, group?.Settings.User, config.User, config.UserSource)
        ?? new(localUser, new Origin(OriginKind.Default));

    /// <summary>Returns the port.</summary>
    /// <param name="config">What the files say, read with the stated user and port.</param>
    public Setting<int> Port(HostConfig config) =>
        First<object>(typed?.Port, host?.Port, group?.Settings.Port, config.Port, config.PortSource)
            is { } found
            ? new((int)found.Value, found.Origin)
            : new(SshTarget.DefaultPort, new Origin(OriginKind.Default));

    private Setting<T>? First<T>(
        T? fromTyped,
        T? fromHost,
        T? fromGroup,
        T? fromConfig,
        ConfigSource? line
    )
        where T : class =>
        fromTyped is not null ? new(fromTyped, new Origin(OriginKind.Typed))
        : fromHost is not null ? new(fromHost, new Origin(OriginKind.Host))
        : fromGroup is not null ? new(fromGroup, new Origin(OriginKind.Group, group!.Name))
        : fromConfig is not null ? new(fromConfig, new Origin(OriginKind.Config, Line: line))
        : null;
}
