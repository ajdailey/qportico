using Avalonia;
using Microsoft.Extensions.Logging;
using QPortico.App;
using QPortico.App.About;
using QPortico.App.Cli;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.Log;
using QPortico.Core.Concurrency;
using QPortico.Core.Config;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;
using QPortico.Ssh;
using QPortico.Terminal.Engine;
using QPortico.Ui;

namespace QPortico.Launcher;

/// <summary>Creates the shared services, runs the user interface and closes the services.</summary>
internal static class Gui
{
    /// <summary>Runs until the main window has closed.</summary>
    /// <param name="commandLine">The parsed command line.</param>
    /// <param name="names">Hides the names of users in the log.</param>
    /// <param name="errors">Gets the folder of the crash files.</param>
    /// <returns>The exit status.</returns>
    internal static int Run(CommandLine commandLine, SecretNames names, UnhandledErrors errors)
    {
        var os = OsTraits.Current;
        os.SurviveSizeLimit();
        os.RepeatHeldKeys();
        // For the programs of the user, which get the buses as they are.
        var environment = LocalComputer.Environment(os);
        // Here already: a start that fails opens a window too.
        var refused = os.RefuseRemoteBuses();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Path.IsPathFullyQualified(home))
        {
            // .NET gives an empty path for a folder that does not exist. The known hosts and keys
            // are there, so another settings folder does not help.
            return Fail(UiText.StartNoHome);
        }
        SettingsLocation location;
        try
        {
            location = SettingsLocation.Resolve(
                commandLine.Settings,
                AppContext.BaseDirectory,
                os,
                Environment.GetEnvironmentVariable,
                home
            );
        }
        catch (IOException) when (commandLine.Settings is not null)
        {
            return Fail(UiText.StartBadSettings);
        }
        var recent = new RecentLog();
        var file = new LogFile(Path.Combine(location.Folder, "logs"), os);
        using var logs = new LogHub(Console.Error, commandLine.Level, recent, file, names);
        var log = logs.CreateLogger(nameof(Gui));
        errors.Folder = file.Folder;
        Protect(os, log);
        foreach (var name in refused)
        {
            log.LogWarning("{Name} names another computer and is not used", name);
        }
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
        var hosts = new HostStore(location.Folder, os, logs.CreateLogger<HostStore>(), names);
        // Before the window, which would otherwise show an empty list first.
        hosts.Load();
        if (commandLine.Host is { } text && !MainController.CanOpen(hosts.Current.List, text))
        {
            Console.Error.WriteLine(CommandLine.BadHost(text, names).Error);
            return Program.UsageError;
        }
        using var workers = new Workers(logs.CreateLogger<Workers>());
        var activity = new UiActivity();
        var services = new AppServices(
            workers,
            new AvaloniaUiDispatcher(activity),
            activity,
            location,
            settings,
            hosts,
            new RecentStore(location.Folder, os, logs.CreateLogger<RecentStore>(), names),
            recent,
            file,
            logs,
            names,
            new SessionServices(
                new SshConnector(logs.CreateLogger<SshConnector>(), workers),
                new EngineEmulatorFactory(),
                home,
                Environment.UserName,
                environment
            )
            {
                SavedHosts = id => SavedTarget.Find(hosts.Current.List, id),
                ComputerFolder = os.ComputerSshFolder,
                MachineName = Environment.MachineName,
                UserNumber = os.UserNumber,
                Addresses = LocalComputer.Addresses,
            },
            os
        );
        ShutdownHook? hook = null;
        int status;
        using (
            var keyboard = os.SecureKeyboard.Start(reason =>
                log.LogWarning(
                    "Other programs can read typed passwords, as secure entry failed: {Reason}",
                    reason
                )
            )
        )
        {
            try
            {
                status = AppBuilder
                    .Configure(() =>
                        new QPorticoApplication(
                            () => ComposeMainWindow(services, commandLine.Host, out hook),
                            keyboard,
                            logs.CreateLogger<QPorticoApplication>(),
                            workers
                        )
                    )
                    .UsePlatformDetect()
                    .StartWithClassicDesktopLifetime([]);
            }
            catch (Exception e) when (StartFailure.IsMissingDisplay(e))
            {
                // Below the default level: the user gets the message and no stack trace.
                log.LogInformation(e, "No display");
                return StartFailure.Report(
                    Messages.Get(UiText.StartNoDisplay),
                    Console.Error,
                    window: null
                );
            }
        }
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

    /// <summary>What has to be in place before the toolkit starts and the first password is typed.</summary>
    private static void Protect(OsTraits os, ILogger log)
    {
        if (os.KeepOutOfDumps() is { } reason)
        {
            log.LogWarning("A crash can write passwords to the drive: {Reason}", reason);
        }
        if (os.LoadAhead(QPorticoApplication.TextLibrary) is { } missing)
        {
            log.LogWarning("The program can crash after a font was installed: {Reason}", missing);
        }
    }

    private static int Fail(UiText reason) =>
        StartFailure.Report(Messages.Get(reason), Console.Error, StartFailure.ShowWindow);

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

    private static MainWindow ComposeMainWindow(
        AppServices services,
        string? host,
        out ShutdownHook hook
    )
    {
        var failures = new UiFailures(
            services.Logs.CreateLogger<UiFailures>(),
            TimeProvider.System
        );
        AvaloniaUiDispatcher.OnFailure(failures.Continue);
        var window = new MainWindow(services.Os, services.Activity, services.Logs);
        var controller = new MainController(window, services);
        // Creating and first showing the window is slow and not a stall to report.
        window.Opened += (_, _) =>
        {
            StartWatchdog(services);
            if (host is not null)
            {
                controller.OpenNamed(host);
            }
        };
        hook = new ShutdownHook(
            services.Workers,
            () => services.Ui.Post("shutdown", window.CloseNow),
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
