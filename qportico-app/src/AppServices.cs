using Microsoft.Extensions.Logging;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Concurrency;
using QPortico.Core.Config;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.App;

/// <summary>What the launcher creates once and every controller shares.</summary>
/// <param name="Workers">Runs background tasks.</param>
/// <param name="Ui">Posts to the UI thread.</param>
/// <param name="Activity">Names the UI operation in progress.</param>
/// <param name="Location">The settings folder.</param>
/// <param name="Settings">The saved settings, loaded.</param>
/// <param name="Hosts">The saved hosts, loaded.</param>
/// <param name="RecentHosts">The hosts of the last logins.</param>
/// <param name="Recent">The recent log lines.</param>
/// <param name="LogFile">The debug log file.</param>
/// <param name="Logs">Creates loggers.</param>
/// <param name="Names">Hides the names of users in the log that <paramref name="Logs"/> writes.</param>
/// <param name="Sessions">What sessions need.</param>
/// <param name="Os">The operating system's values.</param>
public sealed record AppServices(
    Workers Workers,
    IUiDispatcher Ui,
    UiActivity Activity,
    SettingsLocation Location,
    SettingsStore Settings,
    HostStore Hosts,
    RecentStore RecentHosts,
    RecentLog Recent,
    LogFile LogFile,
    ILoggerFactory Logs,
    SecretNames Names,
    SessionServices Sessions,
    OsTraits Os
);
