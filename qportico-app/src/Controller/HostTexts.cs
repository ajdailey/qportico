using System.Globalization;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Util.Os;

namespace QPortico.App.Controller;

/// <summary>What the user reads about saved hosts.</summary>
internal static class HostTexts
{
    /// <summary>Makes a row ready to show.</summary>
    /// <param name="row">The row.</param>
    /// <param name="home">The user's home folder, which shows as <c>~</c>.</param>
    internal static HostItem Item(HostRow row, string home) =>
        row switch
        {
            GroupRow group => Group(group),
            SavedRow { Saved: var saved } host => Spoken(
                new HostItem(row.Key, HostItemKind.Host, Name(saved.Host))
                {
                    Detail = Detail(saved),
                    Sessions = host.Sessions,
                    IsWarning = saved.Flaws != HostFlaws.None,
                },
                saved.Group is { } own ? Name(own) : null
            ),
            ConfigRow config => Spoken(
                new HostItem(row.Key, HostItemKind.Host, config.Name),
                Messages.Get(UiText.HostGroupConfig)
            ),
            ConfigFailureRow { Failure: var failure } => Spoken(
                new HostItem(
                    row.Key,
                    HostItemKind.Message,
                    Messages.Format(UiText.HostConfigUnusable, Place(failure, home))
                )
                {
                    IsWarning = true,
                },
                null
            ),
            RecentRow recent => Spoken(
                new HostItem(
                    row.Key,
                    HostItemKind.Host,
                    recent.Saved is { } saved ? Name(saved.Host) : recent.Recent.Typed.ToString()
                )
                {
                    Detail = recent.Saved is { } known
                        ? Detail(known)
                        : recent
                            .Recent.Time.ToLocalTime()
                            .ToString("g", CultureInfo.CurrentCulture),
                    IsWarning = recent.Saved is { Flaws: not HostFlaws.None },
                },
                Messages.Get(UiText.HostGroupRecent)
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };

    /// <summary>Adds where a name of the configuration file leads.</summary>
    internal static HostItem WithDetail(HostItem item, string detail) =>
        Spoken(item with { Detail = detail }, Messages.Get(UiText.HostGroupConfig));

    /// <summary>Returns the name of a host, or what stands for a missing one.</summary>
    internal static string Name(SavedHost host) =>
        host.Flaws.HasFlag(HostFlaws.Name) ? Messages.Get(UiText.HostNoName) : host.Name;

    /// <summary>Returns the name of a group, or what stands for a missing one.</summary>
    internal static string Name(HostGroup group) =>
        group.Flaws.HasFlag(HostFlaws.Name) ? Messages.Get(UiText.HostNoName) : group.Name;

    /// <summary>Returns why a name is refused.</summary>
    internal static UiText Problem(NameProblem problem) =>
        problem switch
        {
            NameProblem.TooLong => UiText.HostNameTooLong,
            NameProblem.Hidden => UiText.HostNameHidden,
            NameProblem.LikeLogin => UiText.HostNameLikeLogin,
            NameProblem.LikeAddress => UiText.HostNameLikeAddress,
            NameProblem.Taken => UiText.HostNameTaken,
            _ => UiText.HostNameBlank,
        };

    /// <summary>Returns the warning about a file that others could write; null once the user has checked the hosts.</summary>
    internal static string? Warning(HostFile file) =>
        file switch
        {
            { State: not HostFileState.Usable } or { Finding: 0 } => null,
            { Writers: OtherWriters.None } => Messages.Format(UiText.HostsWritersBefore, file.Path),
            { Writers: null } => Messages.Format(UiText.HostsWritersUnknown, file.Path),
            _ => Messages.Format(UiText.HostsOtherWriters, file.Path),
        };

    /// <summary>Returns why a change was not saved.</summary>
    internal static UiText Problem(HostSave result) =>
        result switch
        {
            HostSave.Unusable => UiText.HostSaveUnusable,
            HostSave.Full => UiText.HostSaveFull,
            HostSave.NameTaken => UiText.HostNameTaken,
            HostSave.GroupGone => UiText.HostSaveGroupGone,
            HostSave.Changed => UiText.HostSaveChanged,
            _ => UiText.HostSaveFailed,
        };

    /// <summary>Says what a field has without a value of its own, or what its value replaces.</summary>
    /// <param name="isStated">Whether the field has one.</param>
    /// <param name="below">What counts without it.</param>
    /// <param name="home">The user's home folder.</param>
    internal static string Source(bool isStated, Setting<string> below, string home) =>
        Messages.Format(
            isStated ? UiText.HostSourceReplaces : UiText.HostSourceEmpty,
            Messages.Format(
                below.Origin.Kind switch
                {
                    OriginKind.Group => UiText.HostFromGroup,
                    OriginKind.Config => UiText.HostFromConfig,
                    _ => UiText.HostFromDefault,
                },
                SessionTexts.Short(below.Value),
                below.Origin switch
                {
                    { Group: { } group } => group,
                    { Line: { } line } => ConfigTexts.Place(Shorten(line.Path, home), line.Line),
                    _ => "",
                }
            )
        );

    /// <summary>Names a file of the configuration, and its line.</summary>
    internal static string Place(ConfigException failure, string home) =>
        ConfigTexts.Place(Shorten(failure.Path, home), failure.Line);

    private static string Shorten(string path, string home) =>
        path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? "~" + path[home.Length..].Replace(Path.DirectorySeparatorChar, '/')
            : path;

    private static string Detail(SavedTarget saved) =>
        saved.Flaws.HasFlag(HostFlaws.Kind) ? Messages.Get(UiText.HostNeedsNewer)
        : saved.Flaws != HostFlaws.None ? Messages.Get(UiText.HostIsDamaged)
        : HostRequest.Of(saved).Stated.ToString();

    private static HostItem Group(GroupRow row)
    {
        var name = row.Key switch
        {
            GroupRow.Favorites => Messages.Get(UiText.HostGroupFavorites),
            GroupRow.NoGroup => Messages.Get(UiText.HostGroupNone),
            GroupRow.Config => Messages.Get(UiText.HostGroupConfig),
            GroupRow.Recent => Messages.Get(UiText.HostGroupRecent),
            _ => Name(row.Group!),
        };
        var isDamaged = row.Group is { Flaws: not HostFlaws.None };
        var count = row.Count.ToString(CultureInfo.CurrentCulture);
        return new HostItem(row.Key, HostItemKind.Group, name)
        {
            Detail = isDamaged ? Messages.Get(UiText.HostIsDamaged) : count,
            IsOpen = row.IsOpen,
            IsWarning = isDamaged,
            Spoken = Messages.Format(
                row.IsOpen ? UiText.HostSpokenOpen : UiText.HostSpokenClosed,
                name,
                isDamaged ? Messages.Get(UiText.HostIsDamaged) : count
            ),
        };
    }

    private static HostItem Spoken(HostItem item, string? group)
    {
        string?[] parts =
        [
            item.Name,
            item.Detail,
            item.Sessions switch
            {
                0 => null,
                1 => Messages.Get(UiText.HostSpokenSession),
                var count => Messages.Format(UiText.HostSpokenSessions, count),
            },
            group is null ? null : Messages.Format(UiText.HostSpokenGroup, group),
        ];
        return item with
        {
            Spoken = string.Join(", ", parts.Where(part => !string.IsNullOrEmpty(part))),
        };
    }
}
