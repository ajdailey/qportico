using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>Runs what the user chooses on a row of the panel or in its menus. Runs on the UI thread.</summary>
/// <param name="view">The main window.</param>
/// <param name="services">The shared services, with the list.</param>
/// <param name="sessions">Opens the sessions.</param>
/// <param name="editor">Opens the edit window.</param>
/// <param name="changes">Changes the list.</param>
/// <param name="readAgain">Reads the files again.</param>
internal sealed class HostChoices(
    IMainView view,
    AppServices services,
    SessionsController sessions,
    HostEditController editor,
    HostChanges changes,
    Action readAgain
)
{
    private HostList List => services.Hosts.Current.List;

    /// <summary>
    /// Opens the edit window to save the host of a session: what the user typed, so that the configuration file still
    /// counts for the rest.
    /// </summary>
    internal void Save(SessionController session) =>
        editor.New(Typed(session.Request.Typed), host =>
        {
            if (SavedTarget.Find(List, host.Id) is { } saved)
            {
                session.SaveAs(saved);
            }
        });

    /// <summary>Runs a choice.</summary>
    /// <param name="row">The row it was made on; null for none.</param>
    /// <param name="action">The choice.</param>
    /// <param name="groupId">The id of the group for <see cref="HostAction.Move"/>; null for none.</param>
    internal void Run(HostRow? row, HostAction action, string? groupId)
    {
        switch (action)
        {
            case HostAction.TryAgain:
                readAgain();
                return;
            case HostAction.StartNew:
                view.Hosts.Ask(
                    new ConfirmQuestion(
                        Messages.Get(UiText.HostStartNewTitle),
                        Messages.Format(UiText.HostStartNewText, services.Hosts.Current.Path),
                        UiText.ButtonStartNewNow
                    ),
                    changes.StartNew
                );
                return;
            case HostAction.ClearRecent:
                changes.ForgetRecent();
                return;
        }
        switch (row)
        {
            case SavedRow { Saved: var saved }:
                Choose(saved, action, groupId);
                break;
            case GroupRow { Group: { } group } when action == HostAction.Edit:
                editor.Edit(group);
                break;
            case GroupRow { Group: { } group } when action == HostAction.Delete:
                Delete(group);
                break;
            case ConfigRow config:
                Choose(new Destination(config.Name, null), null, action);
                break;
            case RecentRow recent:
                Choose(recent.Recent.Typed, recent.Saved, action);
                break;
            case var any when action == HostAction.NewHost:
                editor.New(New("", "") with { GroupId = (any as GroupRow)?.Group?.Id });
                break;
            case null or GroupRow when action == HostAction.NewGroup:
                editor.NewGroup();
                break;
        }
    }

    private void Choose(SavedTarget saved, HostAction action, string? groupId)
    {
        var host = saved.Host;
        switch (action)
        {
            case HostAction.Connect when saved.Flaws.HasFlag(HostFlaws.Kind):
                view.ShowNotice(Messages.Get(UiText.HostNeedsNewer));
                break;
            case HostAction.Connect when saved.Flaws != HostFlaws.None:
            case HostAction.Edit when !saved.Flaws.HasFlag(HostFlaws.Kind):
                editor.Edit(host);
                break;
            case HostAction.Connect:
                sessions.Open(HostRequest.Of(saved));
                break;
            case HostAction.GoToSession:
                sessions.Select(host.Id);
                break;
            case HostAction.Duplicate:
                editor.New(host with { Id = HostList.NewId(), Name = Free(host.Name) });
                break;
            case HostAction.Favorite:
                changes.Change(host.Id, now => now with { IsFavorite = !host.IsFavorite });
                break;
            case HostAction.Move:
                changes.Change(host.Id, now => now with { GroupId = groupId });
                break;
            case HostAction.NewGroup:
                editor.NewGroup(host);
                break;
            case HostAction.CopyAddress:
                Copy(host.Address);
                break;
            case HostAction.Delete:
                view.Hosts.Ask(
                    new ConfirmQuestion(
                        Messages.Get(UiText.HostDeleteTitle),
                        Messages.Format(UiText.HostDeleteText, HostTexts.Name(host)),
                        UiText.ButtonDelete
                    ),
                    () => changes.Delete(host)
                );
                break;
        }
    }

    /// <summary>A name of the configuration file, or a recent host.</summary>
    private void Choose(Destination typed, SavedTarget? saved, HostAction action)
    {
        switch (action)
        {
            case HostAction.Connect when saved is { Flaws: not HostFlaws.None }:
                Choose(saved, action, null);
                break;
            case HostAction.Connect:
                sessions.Open(
                    saved is null
                        ? typed
                        : new HostRequest(typed with { Host = saved.Host.Address }, saved)
                );
                break;
            case HostAction.Save when saved is null:
                editor.New(Typed(typed));
                break;
            case HostAction.CopyAddress:
                Copy(saved?.Host.Address ?? typed.Host);
                break;
        }
    }

    private void Delete(HostGroup group)
    {
        var members = List.Hosts.Count(host => host.GroupId == group.Id);
        view.Hosts.Ask(
            new ConfirmQuestion(
                Messages.Get(UiText.HostDeleteTitle),
                Messages.Format(
                    group.Flaws == HostFlaws.None
                        ? UiText.HostDeleteGroupText
                        : UiText.HostDeleteDamagedGroupText,
                    HostTexts.Name(group),
                    members
                ),
                UiText.ButtonDelete
            ),
            () => changes.Delete(group)
        );
    }

    private void Copy(string address) =>
        view.CopyText(address, () => view.ShowNotice(Messages.Get(UiText.NoticeNotCopied)));

    private static SavedHost Typed(Destination typed) =>
        New(typed.Host, typed.Host) with
        {
            // A user that cannot be saved can be a password, and the window would show it.
            Settings = new HostSettings(
                typed.User is { } user && HostRules.IsUser(user) ? user : null,
                typed.Port
            ),
        };

    private static SavedHost New(string name, string address) =>
        new(HostList.NewId(), name, address);

    /// <summary>Returns the name with the first number that makes it free; the user can change it.</summary>
    private string Free(string name) =>
        Enumerable
            .Range(2, HostRules.MostHosts)
            .Select(number => $"{name} {number}")
            .First(each => List.CheckHostName(each, null) != NameProblem.Taken);
}
