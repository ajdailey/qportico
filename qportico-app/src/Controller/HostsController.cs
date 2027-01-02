using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>
/// Shows the saved hosts, those of <c>~/.ssh/config</c> and the recent ones in the panel, and runs what the user chooses
/// there. Runs on the UI thread.
/// </summary>
internal sealed class HostsController
{
    private readonly IMainView _main;
    private readonly IHostsView _view;
    private readonly AppServices _services;
    private readonly SettingsSaver _saver;
    private readonly SessionsController _sessions;
    private readonly HostEditController _editor;
    private readonly HostChanges _changes;
    private readonly HostReader _reader;
    private readonly HostChoices _choices;
    private Dictionary<string, HostRow> _rows = [];
    private HostPanelContent? _shown;
    private HostSearch _search = new("");
    private string? _selected;
    private bool _isShown;

    /// <summary>What the warning is about.</summary>
    private int _finding;

    /// <summary>Shows the list as it was read before the window, and reads the rest once the window is active.</summary>
    /// <param name="view">The main window.</param>
    /// <param name="services">The shared services.</param>
    /// <param name="saver">Saves how the panel looks.</param>
    /// <param name="sessions">Opens and counts the sessions.</param>
    /// <param name="work">Saves while the busy cursor shows.</param>
    /// <param name="ifOpen">Runs what it gets, unless the window has closed.</param>
    /// <param name="clock">Gives the time of a login, and waits out a pause in typing.</param>
    internal HostsController(
        IMainView view,
        AppServices services,
        SettingsSaver saver,
        SessionsController sessions,
        BusyWork work,
        Action<Action> ifOpen,
        TimeProvider clock
    )
    {
        _main = view;
        _view = view.Hosts;
        _services = services;
        _saver = saver;
        _sessions = sessions;
        _changes = new HostChanges(
            services,
            work,
            reason => ifOpen(() => view.ShowNotice(Messages.Get(reason))),
            () => ifOpen(Changed)
        );
        _editor = new HostEditController(
            _view,
            services,
            work,
            new HostSources(services, clock),
            id =>
                ifOpen(() =>
                {
                    Changed();
                    Select(id);
                })
        );
        _reader = new HostReader(services, clock, () => ifOpen(Changed));
        _view.Menu = key =>
            key is null ? HostMenus.Add
            : _rows.TryGetValue(key, out var row) ? HostMenus.Of(row, File.List)
            : [];
        _view.Activated += _reader.Read;
        _view.Searched += text =>
        {
            _search = new HostSearch(text);
            Show();
        };
        _view.Selected += key =>
        {
            _selected = key;
            _reader.ReadDetail(Row(key) is ConfigRow row ? row.Name : null);
        };
        _view.Toggled += (key, isOpen) =>
            Save(hosts => hosts with { Closed = hosts.Closed.With(key, !isOpen) });
        _view.Resized += width => Save(hosts => hosts with { Width = width });
        _choices = new HostChoices(view, services, sessions, _editor, _changes, _reader.Read);
        _view.Chosen += (key, action, groupId) =>
        {
            if (action == HostAction.Checked)
            {
                services.Hosts.Check(_finding);
                Show();
                return;
            }
            _choices.Run(Row(key), action, groupId);
        };
        sessions.ConnectedChanged += Show;
        sessions.LoggedIn += request =>
        {
            if (Settings.KeepsRecent)
            {
                _changes.Remember(
                    new RecentHost(request.Typed, request.Saved?.Host.Id, clock.GetUtcNow())
                );
            }
        };
        _view.SetWidth(Settings.Width);
        SetShown(Settings.IsShown);
        Show();
    }

    /// <summary>Saves a host beside the edit window.</summary>
    internal HostChanges Changes => _changes;

    private HostPanelSettings Settings => _saver.Latest.Hosts;

    private HostFile File => _services.Hosts.Current;

    /// <summary>Runs a command.</summary>
    /// <returns>False when it is not one of this controller's.</returns>
    internal bool Execute(CommandId command)
    {
        switch (command)
        {
            case CommandId.HostsPanel when _isShown:
                SetShown(false);
                Save(hosts => hosts with { IsShown = false });
                return true;
            case CommandId.HostsPanel or CommandId.OpenSavedHost:
                if (!_isShown)
                {
                    SetShown(true);
                    Save(hosts => hosts with { IsShown = true });
                }
                _view.FocusSearch();
                return true;
            case CommandId.SaveHost:
                if (_sessions.Unsaved is { } session)
                {
                    _choices.Save(session);
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>Keeps the hosts of the last logins, or none and deletes the list, and saves the choice.</summary>
    internal void SetKeepsRecent(bool keeps)
    {
        Save(hosts => hosts with { KeepsRecent = keeps });
        if (!keeps)
        {
            _changes.ForgetRecent();
        }
    }

    private void SetShown(bool isShown)
    {
        _isShown = isShown;
        _main.SetMark(CommandId.HostsPanel, isShown);
        _view.SetShown(isShown);
    }

    private void Save(Func<HostPanelSettings, HostPanelSettings> change)
    {
        _saver.Save(settings => settings with { Hosts = change(settings.Hosts) });
        Show();
    }

    private HostRow? Row(string? key) => key is null ? null : _rows.GetValueOrDefault(key);

    /// <summary>Shows a list that has changed, and tells the sessions.</summary>
    private void Changed()
    {
        Show();
        _sessions.HostsChanged();
    }

    private void Show()
    {
        var home = _services.Sessions.Home;
        var rows = HostRows.Of(
            new HostRowSources(File.List)
            {
                Config = _reader.Names,
                ConfigFailure = _reader.Failure,
                Recent = Settings.KeepsRecent ? _services.RecentHosts.Current : [],
                Sessions = _sessions.Connected,
                Closed = Settings.Closed.Keys,
            },
            _search
        );
        _rows = rows.ToDictionary(row => row.Key, StringComparer.Ordinal);
        var file = File;
        _finding = file.Finding;
        var content = Content([
            .. rows.Select(row =>
                row is ConfigRow config && config.Name == _reader.Detail?.Name
                    ? HostTexts.WithDetail(HostTexts.Item(row, home), _reader.Detail.Value.Text)
                    : HostTexts.Item(row, home)
            ),
        ]) with
        {
            Warning = HostTexts.Warning(file),
        };
        if (
            _shown is { } shown
            && shown.Warning == content.Warning
            && shown.Note == content.Note
            && shown.Actions.SequenceEqual(content.Actions)
            && shown.Items.SequenceEqual(content.Items)
        )
        {
            return;
        }
        _shown = content;
        _view.Show(content);
    }

    private HostPanelContent Content(IReadOnlyList<HostItem> items) =>
        File.State switch
        {
            HostFileState.Damaged => new(
                items,
                Messages.Format(UiText.HostsDamaged, File.Path),
                [HostAction.TryAgain, HostAction.StartNew]
            ),
            HostFileState.Newer => new(items, Messages.Format(UiText.HostsNewer, File.Path), []),
            _ when _search.IsActive => new(
                items,
                items.Count == 0 ? Messages.Get(UiText.HostsNothingFound) : null,
                []
            ),
            _ when File.List.Hosts.Count + File.List.Groups.Count == 0 => new(
                items,
                Messages.Get(UiText.HostsEmpty),
                [HostAction.NewHost]
            ),
            _ => new(items, null, []),
        };

    private void Select(string id)
    {
        if (File.List.Find(id) is { } host)
        {
            _view.SelectItem($"{host.GroupId ?? GroupRow.NoGroup}:{id}");
        }
        else
        {
            _view.SelectItem(id);
        }
    }
}
