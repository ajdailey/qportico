using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Microsoft.Extensions.Logging;
using QPortico.App;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Hosts;
using QPortico.App.Log;
using QPortico.App.Tests.Session;
using QPortico.Core.Concurrency;
using QPortico.Core.Config;
using QPortico.Core.Logging;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ui.Platform;
using QPortico.Ui.Session;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests;

/// <summary>The main window with its controller, over a scripted host and emulator.</summary>
internal sealed class WindowFixture : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("qportico-ui-").FullName;
    private readonly RecentLog _recent = new();
    private readonly Workers _workers;

    /// <summary>Opens the window.</summary>
    /// <param name="os">The platform the window behaves as; Linux by default. Files use the real one.</param>
    /// <param name="terminals">Creates the emulators; <see cref="Terminals"/> by default.</param>
    /// <param name="hosts">The saved hosts, which show in the panel; null hides it.</param>
    internal WindowFixture(
        OsTraits? os = null,
        ITerminalEmulatorFactory? terminals = null,
        HostList? hosts = null
    )
    {
        // A test can take longer between two keys than a system between two repeats.
        HeldKey.Clock = KeyClock;
        var file = new LogFile(Path.Combine(_folder, "logs"), OsTraits.Current);
        Logs = new LogHub(TextWriter.Null, LogLevel.Warning, _recent, file, Names);
        _workers = new Workers(Logs.CreateLogger<Workers>());
        Settings = new SettingsStore(_folder, OsTraits.Current, Logs.CreateLogger<SettingsStore>());
        Hosts = new HostStore(_folder, OsTraits.Current, Logs.CreateLogger<HostStore>(), Names);
        Recent = new RecentStore(
            _folder,
            OsTraits.Current,
            Logs.CreateLogger<RecentStore>(),
            Names
        );
        if (hosts is null)
        {
            // The sizes of the terminals in most tests are those without it.
            File.WriteAllText(
                Path.Combine(_folder, SettingsStore.FileName),
                "version=1\nhosts.panel=false\n"
            );
            Settings.Load();
        }
        else
        {
            Assert.Equal(
                HostSave.Saved,
                Task.Run(() => Hosts.UpdateAsync(_ => hosts)).GetAwaiter().GetResult()
            );
        }
        Window = new MainWindow(os ?? new LinuxTraits(), Activity, Logs);
        Controller = new MainController(
            Window,
            new AppServices(
                _workers,
                new AvaloniaUiDispatcher(Activity),
                Activity,
                new SettingsLocation(_folder, SettingsMode.Requested),
                Settings,
                Hosts,
                Recent,
                _recent,
                file,
                Logs,
                Names,
                new SessionServices(
                    Ssh,
                    terminals ?? Terminals,
                    _folder,
                    "me",
                    new Dictionary<string, string>()
                )
                {
                    SavedHosts = id => SavedTarget.Find(Hosts.Current.List, id),
                },
                OsTraits.Current
            )
        );
        Window.Show();
    }

    internal UiActivity Activity { get; } = new();

    /// <summary>Tells how long a key has not repeated.</summary>
    internal StoppedClock KeyClock { get; } = new();

    internal SecretNames Names { get; } = new();

    internal LogHub Logs { get; }

    /// <summary>The records Show Log shows.</summary>
    internal IReadOnlyList<string> Log => _recent.Snapshot();

    internal SettingsStore Settings { get; }

    internal HostStore Hosts { get; }

    internal RecentStore Recent { get; }

    /// <summary>The home and settings folder.</summary>
    internal string Folder => _folder;

    internal MainWindow Window { get; }

    internal MainController Controller { get; }

    internal FakeSsh Ssh { get; } = new();

    internal FakeTerminals Terminals { get; } = new();

    internal SessionView Session => Assert.IsType<SessionView>(Window.SelectedSession);

    internal TerminalControl Terminal => Session.Terminal!;

    public void Dispose()
    {
        Window.CloseNow();
        Task.Run(() => _workers.CloseAsync(TestSettings.Bound)).GetAwaiter().GetResult();
        _workers.Dispose();
        Logs.Dispose();
        Directory.Delete(_folder, recursive: true);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
    }

    /// <summary>Opens a session and waits until its tab shows output.</summary>
    internal async Task<(FakeShell Shell, FakeEmulator Emulator)> Open(string host = "river")
    {
        Controller.Open(Destination.Parse(host)!);
        var session = Session;
        var emulator = await Task.Run(Terminals.Next);
        var connection = await Task.Run(Ssh.NextConnection);
        var shell = await connection.Shell.Bounded();
        shell.Send("ready");
        await Wait.Until(() => session.Terminal!.Frame?.Row(0)[0].Text == "ready");
        return (shell, emulator);
    }

    internal static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal CommandMenuItem Item(CommandId command) =>
        Assert.IsType<WindowMenuBar>(Window.MenuBar).Item(command);

    internal void Choose(CommandId command) =>
        Item(command).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
}
