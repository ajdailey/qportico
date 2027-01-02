using QPortico.App.Hosts;
using QPortico.App.I18n;

namespace QPortico.App.Controller;

/// <summary>Saves what the user changes in the panel without the edit window. Call it on the UI thread.</summary>
/// <param name="services">The files.</param>
/// <param name="work">Saves while the busy cursor shows.</param>
/// <param name="failed">Shows why a change is not saved.</param>
/// <param name="changed">Called after each attempt.</param>
internal sealed class HostChanges(
    AppServices services,
    BusyWork work,
    Action<UiText> failed,
    Action changed
)
{
    /// <summary>Changes a host as the file has it now.</summary>
    internal void Change(string id, Func<SavedHost, SavedHost> change) =>
        Save(list =>
        {
            if (list.Find(id) is not { Flaws: HostFlaws.None } host)
            {
                return HostSave.Changed;
            }
            var after = change(host);
            return
                after.GroupId != host.GroupId
                && after.GroupId is not null
                && list.FindGroup(after.GroupId) is null
                ? HostSave.GroupGone
                : list.With(after);
        });

    /// <summary>Adds a host, unless its name or group does not fit the file.</summary>
    /// <param name="host">The host.</param>
    /// <param name="done">Called with the result after the panel shows it. Not called once the program ends.</param>
    internal void Add(SavedHost host, Action<HostSave> done) =>
        work.StartTask(
            "add-host",
            _ =>
                services.Hosts.UpdateAsync(list =>
                    list.CheckHostName(host.Name, host.Id) == NameProblem.Taken ? HostSave.NameTaken
                    : host.GroupId is not null && list.FindGroup(host.GroupId) is null
                        ? HostSave.GroupGone
                    : list.With(host)
                ),
            result =>
            {
                changed();
                done(result);
            }
        );

    /// <summary>Deletes a host, also from the recent ones.</summary>
    internal void Delete(SavedHost host)
    {
        Save(list => list.Without(host));
        Update(hosts => [.. hosts.Where(recent => recent.HostId != host.Id)]);
    }

    /// <summary>Deletes a group; its hosts stay.</summary>
    internal void Delete(HostGroup group) =>
        Save(list => list.FindGroup(group.Id) is { } now ? list.Without(now) : list);

    /// <summary>Gives the damaged file another name.</summary>
    internal void StartNew() =>
        work.StartTask(
            "start-new-hosts",
            _ => services.Hosts.StartNewAsync(),
            isDone => End(isDone ? null : UiText.HostSaveFailed)
        );

    /// <summary>Puts a host among the recent ones.</summary>
    internal void Remember(RecentHost host) => Update(hosts => hosts.With(host));

    /// <summary>Forgets the recent hosts.</summary>
    internal void ForgetRecent() => Update(_ => []);

    private void Save(Func<HostList, HostChange> change) =>
        work.StartTask(
            "change-hosts",
            _ => services.Hosts.UpdateAsync(change),
            result => End(result == HostSave.Saved ? null : HostTexts.Problem(result))
        );

    /// <summary>The user does not wait for it, so no busy cursor shows.</summary>
    private void Update(Func<IReadOnlyList<RecentHost>, IReadOnlyList<RecentHost>> change) =>
        services.Workers.TryStart("save-recent-hosts", async _ =>
        {
            var isSaved = await services.RecentHosts.UpdateAsync(change).ConfigureAwait(false);
            services.Ui.Post("recent-hosts-saved", () =>
                End(isSaved ? null : UiText.NoticeRecentNotSaved)
            );
        });

    private void End(UiText? reason)
    {
        if (reason is { } text)
        {
            failed(text);
        }
        changed();
    }
}
