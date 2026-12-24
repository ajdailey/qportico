using Microsoft.Extensions.Logging;
using QPortico.App.Config;
using QPortico.App.Controller;
using QPortico.App.Log;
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

    internal Services()
    {
        var recent = new RecentLog();
        var file = new LogFile(_folder.File("settings", "logs"), OsTraits.Current);
        _logs = new LogHub(TextWriter.Null, LogLevel.Warning, recent, file);
        Settings = _folder.File("settings");
        App = new AppServices(
            new Workers(_logs.CreateLogger<Workers>()),
            Ui,
            new UiActivity(),
            new SettingsLocation(Settings, SettingsMode.Requested),
            new SettingsStore(Settings, OsTraits.Current, _logs.CreateLogger<SettingsStore>()),
            recent,
            file,
            _logs,
            OsTraits.Current
        );
    }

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
