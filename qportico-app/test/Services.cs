using Microsoft.Extensions.Logging;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.Tests.Session;
using QPortico.Core.Concurrency;
using QPortico.Core.Config;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests;

/// <summary>Real services over a temporary settings folder, with a UI thread the test runs.</summary>
internal sealed class Services : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly LogHub _logs;

    /// <summary>Creates the services.</summary>
    /// <param name="os">What the controllers see; the running system by default.</param>
    /// <param name="hostsOs">What the list of hosts sees; the running system by default.</param>
    internal Services(OsTraits? os = null, OsTraits? hostsOs = null)
    {
        var names = new SecretNames();
        var recent = new RecentLog();
        var file = new LogFile(_folder.File("settings", "logs"), OsTraits.Current);
        _logs = new LogHub(TextWriter.Null, LogLevel.Warning, recent, file, names);
        Settings = _folder.File("settings");
        Config = new MockConfigFiles(Home);
        var hosts = new HostStore(
            Settings,
            hostsOs ?? OsTraits.Current,
            _logs.CreateLogger<HostStore>(),
            names
        );
        App = new AppServices(
#pragma warning disable CA2000 // Dispose of this class disposes the workers.
            new Workers(_logs.CreateLogger<Workers>()),
#pragma warning restore CA2000
            Ui,
            Ui.Activity,
            new SettingsLocation(Settings, SettingsMode.Requested),
            new SettingsStore(Settings, OsTraits.Current, _logs.CreateLogger<SettingsStore>()),
            hosts,
            new RecentStore(Settings, OsTraits.Current, _logs.CreateLogger<RecentStore>(), names),
            recent,
            file,
            _logs,
            names,
            new SessionServices(Ssh, Terminals, Home, "me", new Dictionary<string, string>())
            {
                ComputerFolder = MockConfigFiles.Computer,
                ConfigFiles = _ => Config,
                SavedHosts = id => SavedTarget.Find(hosts.Current.List, id),
            },
            os ?? OsTraits.Current
        );
    }

    internal FakeSsh Ssh { get; } = new();

    internal MockConfigFiles Config { get; }

    internal FakeTerminals Terminals { get; } = new();

    internal string Home => _folder.File("home");

    internal ManualUiDispatcher Ui { get; } = new();

    internal string Settings { get; }

    internal AppServices App { get; }

    public void Dispose()
    {
        Assert.Empty(
            Task.Run(() => App.Workers.CloseAsync(TestSettings.Bound)).GetAwaiter().GetResult()
        );
        App.Workers.Dispose();
        _logs.Dispose();
        _folder.Dispose();
    }
}
