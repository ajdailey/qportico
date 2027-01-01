using QPortico.App.Connection;

namespace QPortico.App.Hosts;

/// <summary>A row of the panel.</summary>
/// <param name="Key">Names the row, also after the list has changed.</param>
public abstract record HostRow(string Key);

/// <summary>The head of some rows.</summary>
/// <param name="Key">The id of a group of the user, or one of the constants here.</param>
/// <param name="Group">The group of the user; null for a built-in one.</param>
/// <param name="Count">The number of its hosts.</param>
/// <param name="IsOpen">Whether its rows show.</param>
public sealed record GroupRow(string Key, HostGroup? Group, int Count, bool IsOpen) : HostRow(Key)
{
    // An id has no colon, so none of the user's groups has one of these.

    /// <summary>The favorites.</summary>
    public const string Favorites = ":favorites";

    /// <summary>The hosts without a group.</summary>
    public const string NoGroup = ":none";

    /// <summary>The hosts of <c>~/.ssh/config</c>.</summary>
    public const string Config = ":config";

    /// <summary>The recent hosts.</summary>
    public const string Recent = ":recent";

    /// <summary>The built-in ones.</summary>
    internal static IReadOnlyList<string> BuiltIn { get; } = [Favorites, NoGroup, Config, Recent];
}

/// <summary>A saved host. A favorite has two.</summary>
/// <param name="Key">The key of its group and its id.</param>
/// <param name="Saved">The host.</param>
/// <param name="Sessions">The number of its connected sessions.</param>
public sealed record SavedRow(string Key, SavedTarget Saved, int Sessions) : HostRow(Key);

/// <summary>A name of <c>~/.ssh/config</c>.</summary>
/// <param name="Key">The name behind the key of its group.</param>
/// <param name="Name">The name.</param>
public sealed record ConfigRow(string Key, string Name) : HostRow(Key);

/// <summary>Says why <c>~/.ssh/config</c> gives no hosts.</summary>
/// <param name="Failure">The reason.</param>
public sealed record ConfigFailureRow(Core.Ssh.Config.ConfigException Failure)
    : HostRow(GroupRow.Config + ":failure");

/// <summary>A recent host.</summary>
/// <param name="Key">The key of its group, and the id or what was typed.</param>
/// <param name="Recent">The entry.</param>
/// <param name="Saved">The saved host; null for none, also when it was deleted.</param>
public sealed record RecentRow(string Key, RecentHost Recent, SavedTarget? Saved) : HostRow(Key);
