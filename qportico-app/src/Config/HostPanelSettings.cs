using QPortico.App.Hosts;

namespace QPortico.App.Config;

/// <summary>How the panel with the hosts looks, and whether it has the recent ones.</summary>
public sealed record HostPanelSettings
{
    /// <summary>The least width, in the units of the toolkit.</summary>
    public const int Narrowest = 180;

    /// <summary>The largest width.</summary>
    public const int Widest = 480;

    /// <summary>The width before the user changes it.</summary>
    public const int UsualWidth = 260;

    /// <summary><c>hosts.panel</c>: the panel shows.</summary>
    public bool IsShown { get; init; } = true;

    /// <summary><c>hosts.width</c>: its width.</summary>
    public int Width { get; init; } = UsualWidth;

    /// <summary><c>hosts.closed</c>: the groups whose hosts do not show.</summary>
    public ClosedGroups Closed { get; init; }

    /// <summary><c>hosts.recent</c>: remember the hosts of the last logins.</summary>
    public bool KeepsRecent { get; init; } = true;
}

/// <summary>The keys of the closed groups, see <see cref="GroupRow"/>.</summary>
/// <param name="Text">The saved text, with commas between the keys.</param>
public readonly record struct ClosedGroups(string? Text)
{
    /// <summary>The most keys; the oldest go first. Those of deleted groups count too.</summary>
    internal const int Most = HostRules.MostGroups + 4;

    /// <summary>The keys.</summary>
    internal IReadOnlySet<string> Keys => Split().ToHashSet(StringComparer.Ordinal);

    /// <summary>Reads the saved text; null when it is damaged.</summary>
    internal static ClosedGroups? Parse(string text)
    {
        var groups = new ClosedGroups(text.Length == 0 ? null : text);
        var keys = groups.Split();
        return
            keys.Length <= Most
            && keys.All(key => GroupRow.BuiltIn.Contains(key) || HostRules.IsId(key))
            ? groups
            : null;
    }

    /// <summary>Opens or closes a group.</summary>
    internal ClosedGroups With(string key, bool isClosed)
    {
        string[] keys =
        [
            .. Split().Where(each => each != key),
            .. isClosed ? [key] : Array.Empty<string>(),
        ];
        return new(keys.Length == 0 ? null : string.Join(',', keys.TakeLast(Most)));
    }

    /// <summary>Returns the saved text.</summary>
    public override string ToString() => Text ?? "";

    private string[] Split() => Text?.Split(',') ?? [];
}
