using System.Security.Cryptography;

namespace QPortico.App.Hosts;

/// <summary>The user's hosts and groups. It never changes: each change returns another list.</summary>
/// <param name="groups">The groups, each with an id of its own.</param>
/// <param name="hosts">The hosts, each with an id of its own.</param>
public sealed class HostList(IReadOnlyList<HostGroup> groups, IReadOnlyList<SavedHost> hosts)
{
    private readonly Lazy<Dictionary<string, SavedHost>> _hosts = new(() =>
        hosts.ToDictionary(host => host.Id, StringComparer.Ordinal)
    );
    private readonly Lazy<Dictionary<string, HostGroup>> _groups = new(() =>
        groups.ToDictionary(group => group.Id, StringComparer.Ordinal)
    );

    /// <summary>A list without an entry.</summary>
    public static HostList Empty { get; } = new([], []);

    /// <summary>The groups, in the order of the file.</summary>
    public IReadOnlyList<HostGroup> Groups { get; } = groups;

    /// <summary>The hosts, in the order of the file.</summary>
    public IReadOnlyList<SavedHost> Hosts { get; } = hosts;

    /// <summary>The keys of a newer version beside the two lists.</summary>
    internal KeptKeys Kept { get; init; }

    /// <summary>Makes the id of a new host or group.</summary>
    public static string NewId() => RandomNumberGenerator.GetHexString(16, lowercase: true);

    /// <summary>Returns a host, or null.</summary>
    public SavedHost? Find(string id) => _hosts.Value.GetValueOrDefault(id);

    /// <summary>Returns a group, or null. Takes null for a host without one.</summary>
    public HostGroup? FindGroup(string? id) =>
        id is null ? null : _groups.Value.GetValueOrDefault(id);

    /// <summary>
    /// Returns the host with a name, letter case aside. Null also when several have it, or for a name that is refused.
    /// </summary>
    public SavedHost? Named(string name) =>
        Hosts
            .Where(host =>
                !host.Flaws.HasFlag(HostFlaws.Name) && HostRules.IsSameName(host.Name, name)
            )
            .Take(2)
            .ToList()
            is [var one]
            ? one
            : null;

    /// <summary>Returns what keeps a host from connecting.</summary>
    public HostFlaws FlawsOf(SavedHost host) =>
        host.Flaws
        | (
            host.GroupId is not null && FindGroup(host.GroupId) is not { Flaws: HostFlaws.None }
                ? HostFlaws.Group
                : HostFlaws.None
        );

    /// <summary>Checks the name of a host, also against the others.</summary>
    /// <param name="name">The name.</param>
    /// <param name="id">The host itself, which can keep its name; null for a new one.</param>
    public NameProblem CheckHostName(string name, string? id) =>
        HostRules.CheckName(name) is not NameProblem.None and var problem ? problem
        : Hosts.Any(host => host.Id != id && HostRules.IsSameName(host.Name, name))
            ? NameProblem.Taken
        : NameProblem.None;

    /// <summary>Checks the name of a group, also against the others.</summary>
    /// <inheritdoc cref="CheckHostName" path="/param"/>
    public NameProblem CheckGroupName(string name, string? id) =>
        HostRules.CheckName(name) is not NameProblem.None and var problem ? problem
        : Groups.Any(group => group.Id != id && HostRules.IsSameName(group.Name, name))
            ? NameProblem.Taken
        : NameProblem.None;

    /// <summary>Returns the list with a host in place of the one with its id, or at the end.</summary>
    public HostList With(SavedHost host) =>
        new(Groups, Put(Hosts, host, each => each.Id)) { Kept = Kept };

    /// <summary>Returns the list with a group in place of the one with its id, or at the end.</summary>
    public HostList With(HostGroup group) =>
        new(Put(Groups, group, each => each.Id), Hosts) { Kept = Kept };

    /// <summary>Returns the list without a host.</summary>
    public HostList Without(SavedHost host) =>
        new(Groups, [.. Hosts.Where(each => each.Id != host.Id)]) { Kept = Kept };

    /// <summary>
    /// Returns the list without a group. Its hosts stay and get what it stated: a host that lost a setting of its group
    /// could connect as another user or to another place. Where the host or the group is damaged, the host keeps the id of
    /// the group and connects no more until the user chooses another one.
    /// </summary>
    public HostList Without(HostGroup group) =>
        new(
            [.. Groups.Where(each => each.Id != group.Id)],
            [
                .. Hosts.Select(host =>
                    host.GroupId == group.Id
                    && host.Flaws == HostFlaws.None
                    && group.Flaws == HostFlaws.None
                        ? host with
                        {
                            GroupId = null,
                            Settings = host.Settings.Over(group.Settings),
                        }
                        : host
                ),
            ]
        )
        {
            Kept = Kept,
        };

    /// <summary>Returns the number of entries.</summary>
    public override string ToString() => $"{Hosts.Count} hosts, {Groups.Count} groups";

    private static List<T> Put<T>(IReadOnlyList<T> list, T item, Func<T, string> id)
    {
        var at = list.Select(id).ToList().IndexOf(id(item));
        return at < 0
            ? [.. list, item]
            : [.. list.Select((each, index) => index == at ? item : each)];
    }
}
