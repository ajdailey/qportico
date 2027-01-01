using QPortico.App.Connection;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Hosts;

/// <summary>What the panel shows.</summary>
/// <param name="List">The saved hosts.</param>
internal sealed record HostRowSources(HostList List)
{
    /// <summary>The names of <c>~/.ssh/config</c>.</summary>
    internal IReadOnlyList<string> Config { get; init; } = [];

    /// <summary>Why there are none; null when the file can be used.</summary>
    internal ConfigException? ConfigFailure { get; init; }

    /// <summary>The recent hosts.</summary>
    internal IReadOnlyList<RecentHost> Recent { get; init; } = [];

    /// <summary>The number of connected sessions by the id of the saved host.</summary>
    internal IReadOnlyDictionary<string, int> Sessions { get; init; } =
        new Dictionary<string, int>();

    /// <summary>The keys of the closed groups.</summary>
    internal IReadOnlySet<string> Closed { get; init; } = new HashSet<string>();
}

/// <summary>
/// Makes the rows of the panel: favorites, the groups by name, the hosts without one, those of the configuration file
/// and the recent ones. A group of the user shows also when it is empty; during a search only groups with a hit do, and
/// those are open.
/// </summary>
internal static class HostRows
{
    private static readonly StringComparer _byName = StringComparer.CurrentCultureIgnoreCase;

    /// <summary>Returns the rows.</summary>
    /// <param name="sources">What there is.</param>
    /// <param name="search">What the user looks for.</param>
    internal static IReadOnlyList<HostRow> Of(HostRowSources sources, HostSearch search)
    {
        var list = sources.List;
        List<HostRow> rows = [];
        var hosts = list
            .Hosts.Select(host => SavedTarget.Find(list, host.Id)!)
            .Where(saved =>
                search.Finds(
                    saved.Host.Name,
                    saved.Host.Address,
                    saved.Host.Settings.User ?? saved.Group?.Settings.User,
                    saved.Group?.Name
                )
            )
            .OrderBy(saved => saved.Host.Name, _byName)
            .ThenBy(saved => saved.Host.Id, StringComparer.Ordinal)
            .ToList();
        // A host whose group is missing stands with those without one, where the user can give it another.
        var byGroup = hosts.ToLookup(saved => saved.Group?.Id);
        AddSaved(GroupRow.Favorites, hosts.Where(saved => saved.Host.IsFavorite));
        foreach (
            var group in list
                .Groups.OrderBy(group => group.Name, _byName)
                .ThenBy(group => group.Id, StringComparer.Ordinal)
        )
        {
            AddSaved(group.Id, byGroup[group.Id], group);
        }
        AddSaved(GroupRow.NoGroup, byGroup[null]);
        Add(
            GroupRow.Config,
            [
                .. sources
                    .Config.Where(name => search.Finds(name))
                    .Order(_byName)
                    .Select(name => new ConfigRow($"{GroupRow.Config}:{name}", name)),
                .. sources.ConfigFailure is { } failure && !search.IsActive
                    ? [new ConfigFailureRow(failure)]
                    : Array.Empty<HostRow>(),
            ]
        );
        Add(
            GroupRow.Recent,
            [
                .. sources
                    .Recent.Select(recent => new RecentRow(
                        $"{GroupRow.Recent}:{recent.HostId ?? recent.Typed.ToString()}",
                        recent,
                        recent.HostId is { } id ? SavedTarget.Find(list, id) : null
                    ))
                    .DistinctBy(row => row.Key)
                    .Where(row =>
                        search.Finds(
                            row.Saved?.Host.Name,
                            row.Saved?.Host.Address ?? row.Recent.Typed.Host,
                            row.Recent.Typed.User
                        )
                    ),
            ]
        );
        return rows;

        void AddSaved(string key, IEnumerable<SavedTarget> saved, HostGroup? group = null) =>
            Add(
                key,
                [
                    .. saved.Select(each => new SavedRow(
                        $"{key}:{each.Host.Id}",
                        each,
                        sources.Sessions.GetValueOrDefault(each.Host.Id)
                    )),
                ],
                group
            );

        void Add(string key, IReadOnlyList<HostRow> found, HostGroup? group = null)
        {
            if (found.Count == 0 && (group is null || search.IsActive))
            {
                return;
            }
            var isOpen = search.IsActive || !sources.Closed.Contains(key);
            rows.Add(
                new GroupRow(key, group, found.Count(row => row is not ConfigFailureRow), isOpen)
            );
            if (isOpen)
            {
                rows.AddRange(found);
            }
        }
    }
}
