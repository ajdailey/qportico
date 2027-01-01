using QPortico.App.Connection;

namespace QPortico.App.Hosts;

/// <summary>A host that a login has reached.</summary>
/// <param name="Typed">Where to, as typed. The user is left out when it has a colon, as in <c>name:password</c>.</param>
/// <param name="HostId">The saved host; null when it was none.</param>
/// <param name="Time">When.</param>
public sealed record RecentHost(Destination Typed, string? HostId, DateTimeOffset Time)
{
    /// <summary>Whether two entries lead to the same place, which the list has only once.</summary>
    internal bool IsSame(RecentHost other) =>
        HostId is null && other.HostId is null ? Typed == other.Typed : HostId == other.HostId;

    /// <summary>Returns no name.</summary>
    public override string ToString() => nameof(RecentHost);
}

/// <summary>The last hosts, the newest first.</summary>
public static class RecentHosts
{
    /// <summary>The most entries.</summary>
    public const int Most = 20;

    /// <summary>Puts an entry in front.</summary>
    /// <param name="hosts">The entries.</param>
    /// <param name="host">The new one.</param>
    public static IReadOnlyList<RecentHost> With(
        this IReadOnlyList<RecentHost> hosts,
        RecentHost host
    )
    {
        if (host.Typed.User is { } user && !HostRules.IsUser(user))
        {
            host = host with { Typed = host.Typed with { User = null } };
        }
        return [host, .. hosts.Where(each => !each.IsSame(host)).Take(Most - 1)];
    }
}
