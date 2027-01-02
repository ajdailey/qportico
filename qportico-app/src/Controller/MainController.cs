using Microsoft.Extensions.Logging;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>Handles the main window's commands. Runs on the UI thread.</summary>
public sealed class MainController
{
    private readonly IMainView _view;
    private readonly AppServices _services;
    private readonly HelpController _help;
    private readonly SessionsController _sessions;
    private readonly HostsController _hosts;
    private readonly ConnectController _connect;
    private readonly SettingsSaver _saver;
    private readonly PreferencesController _preferences;
    private bool _asking;
    private bool _closed;

    /// <summary>Connects the controller to its view and applies the saved settings.</summary>
    /// <param name="view">The main window.</param>
    /// <param name="services">The shared services.</param>
    public MainController(IMainView view, AppServices services)
        : this(view, services, TimeProvider.System) { }

    /// <summary>Takes the clock of the work on pictures and of the questions, for tests.</summary>
    internal MainController(IMainView view, AppServices services, TimeProvider clock)
    {
        _view = view;
        _services = services;
        var work = new BusyWork(
            services.Workers,
            services.Ui,
            new BusyCounter(busy => IfOpen(() => view.SetBusy(busy)))
        );
        _help = new HelpController(view, services, work, IfOpen);
        _saver = new SettingsSaver(
            services.Workers,
            services.Ui,
            services.Settings,
            services.Logs.CreateLogger<SettingsSaver>(),
            () => IfOpen(() => view.ShowNotice(Messages.Get(UiText.NoticeNotSaved)))
        );
        view.SetTheme(services.Settings.Current.Theme);
        view.SetPreviewIcon(services.Settings.Current.PreviewIcon);
        _sessions = new SessionsController(
            view,
            services,
            _saver,
            new PictureExport(view, services, work, IfOpen, clock),
            clock
        );
        _hosts = new HostsController(view, services, _saver, _sessions, work, IfOpen, clock);
        _connect = new ConnectController(view, services, _sessions, _hosts.Changes);
        _preferences = new PreferencesController(
            view,
            _saver,
            _sessions,
            _hosts,
            _help,
            new FontList(
                services.Workers,
                services.Ui,
                view.Fonts,
                services.Logs.CreateLogger<FontList>()
            ),
            ChangeTheme
        );
        if (services.Settings.IsNewer)
        {
            view.ShowNotice(Messages.Get(UiText.NoticeNewerSettings));
        }
        new DriveCheck(services, text => IfOpen(() => view.ShowNotice(text))).Start();
        view.CommandChosen += command =>
            services.Activity.Run(command.ToString(), () => Execute(command));
        view.CloseRequested += RequestClose;
        view.Closed += (_, _) =>
        {
            _closed = true;
            _sessions.CloseAll();
            _help.Detach();
        };
    }

    /// <summary>Opens a session in a new tab.</summary>
    /// <param name="destination">Where to connect.</param>
    public void Open(Destination destination) => _sessions.Open(destination);

    /// <summary>Opens a session from the command line; nothing unless <see cref="CanOpen"/>.</summary>
    /// <param name="text">The name of a saved host, or a destination.</param>
    public void OpenNamed(string text)
    {
        if (ConnectController.Find(_services.Hosts.Current.List, text) is { } request)
        {
            _sessions.Open(request);
        }
    }

    /// <summary>Reports whether a text of the command line names a host.</summary>
    /// <param name="hosts">The saved hosts.</param>
    /// <param name="text">The text.</param>
    public static bool CanOpen(HostList hosts, string text) =>
        ConnectController.Find(hosts, text) is not null;

    private void Execute(CommandId command)
    {
        switch (command)
        {
            case CommandId.Exit:
                RequestClose();
                break;
            case CommandId.Connect:
                _connect.Show();
                break;
            case CommandId.Preferences:
                _preferences.Show();
                break;
            case CommandId.ThemeSystem:
                ChangeTheme(ThemeMode.System);
                break;
            case CommandId.ThemeLight:
                ChangeTheme(ThemeMode.Light);
                break;
            case CommandId.ThemeDark:
                ChangeTheme(ThemeMode.Dark);
                break;
            default:
                if (!_sessions.Execute(command) && !_hosts.Execute(command))
                {
                    _help.Execute(command);
                }
                break;
        }
    }

    private void ChangeTheme(ThemeMode mode)
    {
        _view.SetTheme(mode);
        _saver.Save(settings => settings with { Theme = mode });
    }

    /// <summary>Closes the window, after a question while sessions are open.</summary>
    private void RequestClose()
    {
        if (_asking)
        {
            return;
        }
        if (_sessions.LiveCount == 0)
        {
            _view.CloseNow();
            return;
        }
        _asking = true;
        _view.AskClose(Messages.Format(UiText.CloseWindowText, _sessions.LiveCount), close =>
        {
            _asking = false;
            if (close)
            {
                _view.CloseNow();
            }
        });
    }

    /// <summary>Drops a result that arrives after the window has closed.</summary>
    private void IfOpen(Action action)
    {
        if (!_closed)
        {
            action();
        }
    }
}
