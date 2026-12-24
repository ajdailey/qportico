using Avalonia;
using Microsoft.Extensions.Logging;
using QPortico.App.About;
using QPortico.App.Cli;
using QPortico.App.Config;
using QPortico.App.Controller;
using QPortico.App.Log;
using QPortico.Core.Concurrency;
using QPortico.Core.Config;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;
using QPortico.Ui;

namespace QPortico.Launcher;

/// <summary>Creates the shared services, runs the user interface and closes the services.</summary>
internal static class Gui
{
    /// <summary>Runs until the main window has closed.</summary>
    /// <param name="commandLine">The parsed command line.</param>
    /// <returns>The exit status.</returns>
    internal static int Run(CommandLine commandLine)
    {
        var os = OsTraits.Current;
        var location = SettingsLocation.Resolve(
            commandLine.Settings,
            AppContext.BaseDirectory,
            os,
            Environment.GetEnvironmentVariable,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        );
        var recent = new RecentLog();
        var file = new LogFile(Path.Combine(location.Folder, "logs"), os);
        using var logs = new LogHub(Console.Error, commandLine.Level, recent, file);
        var log = logs.CreateLogger(nameof(Gui));
        AppDomain.CurrentDomain.UnhandledException += (_, crash) =>
            CrashLog.Write(
                file.Folder,
                os,
                $"{AppInfo.Name} {AppInfo.Version}, {OsTraits.Description}, {OsTraits.Runtime}",
                crash.ExceptionObject
            );
        var settings = new SettingsStore(location.Folder, os, logs.CreateLogger<SettingsStore>());
        if (settings.Load().DebugLogFile || commandLine.DebugLogFile)
        {
            OpenLogFile(file, log);
        }
        log.LogInformation(
            "{Name} {Version} on {System}",
            AppInfo.Name,
            AppInfo.Version,
            OsTraits.Description
        );
        using var workers = new Workers(logs.CreateLogger<Workers>());
        var services = new AppServices(
            workers,
            new AvaloniaUiDispatcher(),
            new UiActivity(),
            location,
            settings,
            recent,
            file,
            logs,
            os
        );
        ShutdownHook? hook = null;
        var status = AppBuilder
            .Configure(() => new QPorticoApplication(() => ComposeMainWindow(services, out hook)))
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime([]);
        // The UI loop has ended, so blocking this thread holds nothing up; CloseAsync never
        // resumes on it.
        var left = workers.CloseAsync(Workers.CloseBound).GetAwaiter().GetResult();
        if (left.Count > 0)
        {
            log.LogWarning("Still running at exit: {Tasks}", string.Join(", ", left));
        }
        hook?.Dispose();
        return status;
    }

    private static void OpenLogFile(LogFile file, ILogger log)
    {
        try
        {
            file.Open();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Cannot open the debug log file: {Reason}", e.Message);
        }
    }

    private static MainWindow ComposeMainWindow(AppServices services, out ShutdownHook hook)
    {
        var failures = new UiFailures(
            services.Logs.CreateLogger<UiFailures>(),
            TimeProvider.System
        );
        AvaloniaUiDispatcher.OnFailure(failures.Continue);
        var window = new MainWindow(services.Os);
        _ = new MainController(window, services);
        // Creating and first showing the window is slow and not a stall to report.
        window.Opened += (_, _) => StartWatchdog(services);
        hook = new ShutdownHook(
            services.Workers,
            () => services.Ui.Post(window.Close),
            Environment.Exit,
            services.Logs.CreateLogger<ShutdownHook>(),
            ShutdownHook.Bound
        );
        hook.Register();
        return window;
    }

    private static void StartWatchdog(AppServices services)
    {
        var watchdogLog = services.Logs.CreateLogger<EventLoopWatchdog>();
        if (watchdogLog.IsEnabled(LogLevel.Debug))
        {
            new EventLoopWatchdog(
                services.Ui,
                services.Activity,
                watchdogLog,
                EventLoopWatchdog.DefaultInterval,
                EventLoopWatchdog.DefaultBound
            ).Start(services.Workers);
        }
    }
}
