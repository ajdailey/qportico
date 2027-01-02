using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>The menus of the rows.</summary>
internal static class HostMenus
{
    private static readonly HostMenuEntry _connect = new(
        HostAction.Connect,
        UiText.HostMenuConnect
    );
    private static readonly HostMenuEntry _copyAddress = new(
        HostAction.CopyAddress,
        UiText.HostMenuCopyAddress
    );
    private static readonly HostMenuEntry _newHost = new(
        HostAction.NewHost,
        UiText.HostMenuNewHost
    );
    private static readonly HostMenuEntry _newGroup = new(
        HostAction.NewGroup,
        UiText.HostMenuNewGroup
    );

    /// <summary>The menu of the button that adds.</summary>
    internal static IReadOnlyList<HostMenuEntry?> Add { get; } = [_newHost, _newGroup];

    /// <summary>Returns the menu of a row; null stands for a line between two entries.</summary>
    /// <param name="row">The row.</param>
    /// <param name="list">The saved hosts.</param>
    internal static IReadOnlyList<HostMenuEntry?> Of(HostRow row, HostList list) =>
        row switch
        {
            GroupRow { Group: { } group } =>
            [
                _newHost with
                {
                    IsEnabled = group.Flaws == HostFlaws.None,
                },
                _newGroup,
                null,
                new(HostAction.Edit, UiText.HostMenuEdit),
                new(HostAction.Delete, UiText.HostMenuDelete),
            ],
            GroupRow { Key: GroupRow.Recent } =>
            [
                new(HostAction.ClearRecent, UiText.HostMenuClearRecent),
            ],
            GroupRow { Key: GroupRow.Config } => [],
            GroupRow => Add,
            SavedRow host => Of(host, list),
            ConfigRow => [_connect, null, new(HostAction.Save, UiText.HostMenuCopyToSaved)],
            RecentRow recent =>
            [
                _connect,
                null,
                new(HostAction.Save, UiText.HostMenuSave) { IsEnabled = recent.Saved is null },
                _copyAddress,
            ],
            _ => [],
        };

    private static HostMenuEntry?[] Of(SavedRow row, HostList list)
    {
        var host = row.Saved.Host;
        // The entry of a damaged host goes back into the file as it is, until the user has corrected it.
        var isWhole = host.Flaws == HostFlaws.None;
        return
        [
            _connect with
            {
                IsEnabled = row.Saved.Flaws == HostFlaws.None,
            },
            new(HostAction.GoToSession, UiText.HostMenuGoToSession)
            {
                IsEnabled = row.Sessions > 0,
            },
            null,
            new(HostAction.Edit, UiText.HostMenuEdit)
            {
                IsEnabled = !host.Flaws.HasFlag(HostFlaws.Kind),
            },
            new(HostAction.Duplicate, UiText.HostMenuDuplicate) { IsEnabled = isWhole },
            new(HostAction.Favorite, UiText.HostMenuFavorite)
            {
                IsEnabled = isWhole,
                IsChecked = host.IsFavorite,
            },
            new(HostAction.Move, UiText.HostMenuMove)
            {
                IsEnabled = isWhole,
                Entries =
                [
                    new(HostAction.Move, UiText.HostGroupNone) { IsChecked = host.GroupId is null },
                    .. list
                        .Groups.Where(group => group.Flaws == HostFlaws.None)
                        .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(group => new HostMenuEntry(HostAction.Move, UiText.HostMenuMove)
                        {
                            GroupId = group.Id,
                            GroupName = group.Name,
                            IsChecked = host.GroupId == group.Id,
                        }),
                    null,
                    _newGroup,
                ],
            },
            null,
            _copyAddress with
            {
                IsEnabled = !host.Flaws.HasFlag(HostFlaws.Address),
            },
            new(HostAction.Delete, UiText.HostMenuDelete),
        ];
    }
}
