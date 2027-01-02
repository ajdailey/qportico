using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>Opens the edit window for a host or group, checks its fields and saves them. Runs on the UI thread.</summary>
/// <param name="view">Opens the window.</param>
/// <param name="services">The shared services, with the list.</param>
/// <param name="work">Saves while the busy cursor shows.</param>
/// <param name="sources">Finds where the values come from.</param>
/// <param name="saved">Called with the id after a save.</param>
internal sealed class HostEditController(
    IHostsView view,
    AppServices services,
    BusyWork work,
    HostSources sources,
    Action<string> saved
)
{
    private HostList List => services.Hosts.Current.List;

    /// <summary>Opens the window for a host that is not in the list.</summary>
    /// <param name="start">What its fields start with; the id is new.</param>
    /// <param name="then">Called after the save with the host as saved.</param>
    internal void New(SavedHost start, Action<SavedHost>? then = null) =>
        Open(start, Messages.Get(UiText.HostNewTitle), isNew: true, then);

    /// <summary>Opens the window for a host of the list.</summary>
    internal void Edit(SavedHost host) =>
        Open(host, Messages.Format(UiText.HostEditTitle, HostTexts.Name(host)), isNew: false, null);

    /// <summary>Opens the window for a new group.</summary>
    /// <param name="member">The host that goes into it; null for none.</param>
    internal void NewGroup(SavedHost? member = null) =>
        Open(
            new HostGroup(HostList.NewId(), ""),
            Messages.Get(UiText.HostNewGroupTitle),
            isNew: true,
            member
        );

    /// <summary>Opens the window for a group of the list.</summary>
    internal void Edit(HostGroup group) =>
        Open(
            group,
            Messages.Format(UiText.HostEditGroupTitle, HostTexts.Name(group)),
            isNew: false,
            null
        );

    /// <summary>Returns the groups to choose from, none first.</summary>
    internal static IReadOnlyList<HostGroupChoice> Groups(HostList list) =>
        [
            new HostGroupChoice(null, Messages.Get(UiText.HostGroupNone)),
            .. list
                .Groups.Where(group => group.Flaws == HostFlaws.None)
                .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(group => new HostGroupChoice(group.Id, group.Name)),
        ];

    private void Open(SavedHost host, string title, bool isNew, Action<SavedHost>? then)
    {
        var flaws = List.FlawsOf(host);
        var window = view.Edit(
            Form(NameOf(host.Name), host.Address, host.Settings) with
            {
                GroupId = host.GroupId,
                IsFavorite = host.IsFavorite,
            },
            Options(title, flaws, host.Name) with
            {
                Groups = Groups(List),
            }
        );
        window.Edited += form => sources.Find(form, List.FindGroup(form.GroupId), window);
        window.Ended += sources.Forget;
        sources.Find(
            Form(host.Name, host.Address, host.Settings),
            List.FindGroup(host.GroupId),
            window
        );
        var edit = new Entry<SavedHost>(
            host,
            isNew,
            list => list.Find(host.Id),
            (list, name) => list.CheckHostName(name, host.Id),
            (list, entry) =>
                entry.GroupId is not null && list.FindGroup(entry.GroupId) is null
                    ? HostSave.GroupGone
                    : list.With(entry)
        );
        window.Ended += () => edit.HasEnded = true;
        window.Submitted += form =>
        {
            if (Check(window, edit, form, needsAddress: true) is not { } settings)
            {
                return;
            }
            Save(
                window,
                edit,
                now => new SavedHost(host.Id, form.Name.Trim(), form.Address.Trim())
                {
                    GroupId = form.GroupId,
                    IsFavorite = form.IsFavorite,
                    Settings = settings with { Kept = now.Settings.Kept },
                    Kept = now.Kept,
                },
                host.Id,
                form.Name,
                () =>
                {
                    if (List.Find(host.Id) is { } after)
                    {
                        then?.Invoke(after);
                    }
                }
            );
        };
    }

    private void Open(HostGroup group, string title, bool isNew, SavedHost? member)
    {
        var window = view.Edit(
            Form(NameOf(group.Name), "", group.Settings),
            Options(title, group.Flaws, group.Name)
        );
        window.ShowSources(HostSources.OfGroup);
        var edit = new Entry<HostGroup>(
            group,
            isNew,
            list => list.FindGroup(group.Id),
            (list, name) => list.CheckGroupName(name, group.Id),
            (list, entry) =>
            {
                var after = list.With(entry);
                return member is not null && after.Find(member.Id) is { Entry: null } host
                    ? after.With(host with { GroupId = entry.Id })
                    : after;
            }
        );
        window.Ended += () => edit.HasEnded = true;
        window.Submitted += form =>
        {
            if (Check(window, edit, form, needsAddress: false) is { } settings)
            {
                Save(
                    window,
                    edit,
                    now => new HostGroup(group.Id, form.Name.Trim())
                    {
                        Settings = settings with { Kept = now.Settings.Kept },
                        Kept = now.Kept,
                    },
                    group.Id,
                    form.Name,
                    () => { }
                );
            }
        };
    }

    /// <summary>Checks the fields, and shows what is wrong with the first one.</summary>
    private HostSettings? Check<T>(
        IHostEditView window,
        Entry<T> edit,
        HostEditForm form,
        bool needsAddress
    )
        where T : class
    {
        var name = edit.CheckName(List, form.Name.Trim());
        var user = form.User.Trim();
        services.Names.Add(user);
        var port = Destination.ParsePort(form.Port.Trim());
        (UiText? error, var flaw) =
            name != NameProblem.None ? (HostTexts.Problem(name), HostFlaws.Name)
            : needsAddress && !HostRules.IsAddress(form.Address.Trim())
                ? (UiText.HostAddressBad, HostFlaws.Address)
            : user.Contains(':', StringComparison.Ordinal) ? (UiText.HostUserColon, HostFlaws.User)
            : user.Length > 0 && !HostRules.IsUser(user) ? (UiText.HostUserBad, HostFlaws.User)
            : port is null && form.Port.Trim().Length > 0 ? (UiText.ConnectBadPort, HostFlaws.Port)
            : ((UiText?)null, HostFlaws.None);
        window.ShowError(error is { } text ? Messages.Get(text) : null, flaw);
        return error is null ? new HostSettings(user.Length == 0 ? null : user, port) : null;
    }

    private void Save<T>(
        IHostEditView window,
        Entry<T> edit,
        Func<T, T> make,
        string id,
        string name,
        Action then,
        bool replaces = false
    )
        where T : class
    {
        window.SetSaving(true);
        var started = work.StartTask(
            "save-host",
            _ =>
                services.Hosts.UpdateAsync(list =>
                {
                    var now = edit.Find(list);
                    if (!replaces && !edit.IsNew && !Equals(now, edit.Before))
                    {
                        return HostSave.Changed;
                    }
                    return edit.CheckName(list, name.Trim()) == NameProblem.Taken
                        ? HostSave.NameTaken
                        : edit.Put(list, make(now ?? edit.Before));
                }),
            result =>
            {
                if (edit.HasEnded && result != HostSave.Saved)
                {
                    // The user has canceled meanwhile.
                    return;
                }
                window.SetSaving(false);
                if (result == HostSave.Saved)
                {
                    window.CloseWindow();
                    saved(id);
                    then();
                    return;
                }
                window.ShowError(
                    Messages.Get(HostTexts.Problem(result)),
                    result switch
                    {
                        HostSave.NameTaken => HostFlaws.Name,
                        HostSave.GroupGone => HostFlaws.Group,
                        _ => HostFlaws.None,
                    }
                );
                if (result == HostSave.Changed)
                {
                    view.Ask(
                        new ConfirmQuestion(
                            Messages.Get(UiText.HostReplaceTitle),
                            Messages.Format(UiText.HostReplaceText, name.Trim()),
                            UiText.ButtonReplace
                        ),
                        () => Save(window, edit, make, id, name, then, replaces: true)
                    );
                }
            }
        );
        if (!started)
        {
            window.SetSaving(false);
        }
    }

    private static HostEditForm Form(string name, string address, HostSettings settings) =>
        new(
            name,
            address,
            settings.User ?? "",
            settings.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""
        );

    private static HostEditOptions Options(string title, HostFlaws flaws, string name) =>
        new(title)
        {
            Flaws = flaws,
            Error =
                IsLikeLogin(name) ? Messages.Get(UiText.HostNameRemoved)
                : flaws == HostFlaws.None ? null
                : Messages.Get(UiText.HostFieldsDamaged),
        };

    /// <summary>Returns what the name field starts with: not a name that can hold a password.</summary>
    private static string NameOf(string name) => IsLikeLogin(name) ? "" : name;

    private static bool IsLikeLogin(string name) =>
        HostRules.CheckName(name) == NameProblem.LikeLogin;

    /// <summary>What a window edits.</summary>
    /// <param name="Before">The entry as the window showed it first.</param>
    /// <param name="IsNew">Whether the list does not have it yet.</param>
    /// <param name="Find">Finds it in a list.</param>
    /// <param name="CheckName">Checks a name for it.</param>
    /// <param name="Put">Puts it into a list.</param>
    private sealed record Entry<T>(
        T Before,
        bool IsNew,
        Func<HostList, T?> Find,
        Func<HostList, string, NameProblem> CheckName,
        Func<HostList, T, HostChange> Put
    )
        where T : class
    {
        /// <summary>Whether its window has closed.</summary>
        internal bool HasEnded { get; set; }
    }
}
