namespace QPortico.Launcher.Tests;

/// <summary>
/// Every place that starts a background task, with what the user sees while it runs. A new place
/// fails the test until it is listed, so whether it shows a busy cursor is decided each time.
/// </summary>
public sealed class BusyCoverageTests
{
    private const string _workers = "QPortico.Core.Concurrency.Workers::TryStart";

    private const string _busyWork = "QPortico.App.Controller.BusyWork::Start";

    private const string _busyTask = "QPortico.App.Controller.BusyWork::StartTask";

    /// <summary>What the user sees while a task runs.</summary>
    private enum Shows
    {
        /// <summary>The busy cursor; <see cref="Site.Call"/> raises it.</summary>
        Busy,

        /// <summary>Its own display, which <see cref="Site.Call"/> leads to.</summary>
        OwnProgress,

        /// <summary>Nothing: upkeep the user did not start or does not wait for.</summary>
        Upkeep,
    }

    /// <param name="Shows">What the user sees.</param>
    /// <param name="From">The method that makes the call; null for none.</param>
    /// <param name="Call">The call that shows the activity.</param>
    private sealed record Site(Shows Shows, string? From = null, string? Call = null);

    private static readonly Site _upkeep = new(Shows.Upkeep);

    /// <summary>The tab says that it connects, with a Cancel button, until the login succeeds.</summary>
    private static readonly Site _connecting = new(
        Shows.OwnProgress,
        "App.Session.TerminalSession#Connect",
        "QPortico.App.Session.SessionConnecting::.ctor"
    );

    private static readonly Dictionary<string, Site> _sites = new()
    {
        ["App.Controller.BusyWork#StartTask"] = new(
            Shows.Busy,
            "App.Controller.BusyWork#StartTask",
            "QPortico.App.View.BusyCounter::Raise"
        ),
        // It waits for the task's result.
        ["App.Controller.BusyWork#Start"] = new(
            Shows.Busy,
            "App.Controller.BusyWork#Start",
            _busyTask
        ),
        ["App.Controller.HelpController#SwitchDebugLog"] = new(
            Shows.Busy,
            "App.Controller.HelpController#SwitchDebugLog",
            _busyTask
        ),
        // The folders and the licenses of the Help menu.
        ["App.Controller.HelpController#Show"] = new(
            Shows.Busy,
            "App.Controller.HelpController#Show",
            _busyWork
        ),
        // Copies or saves a picture.
        ["App.Controller.PictureExport#Run"] = new(
            Shows.Busy,
            "App.Controller.PictureExport#Run",
            _busyWork
        ),
        // Changes the saved hosts.
        ["App.Controller.HostChanges#Save"] = new(
            Shows.Busy,
            "App.Controller.HostChanges#Save",
            _busyTask
        ),
        ["App.Controller.HostChanges#Add"] = new(
            Shows.Busy,
            "App.Controller.HostChanges#Add",
            _busyTask
        ),
        ["App.Controller.HostChanges#StartNew"] = new(
            Shows.Busy,
            "App.Controller.HostChanges#StartNew",
            _busyTask
        ),
        ["App.Controller.HostEditController#Save"] = new(
            Shows.Busy,
            "App.Controller.HostEditController#Save",
            _busyTask
        ),
        // The recent hosts.
        ["App.Controller.HostChanges#Update"] = _upkeep,
        // Reads the files behind the panel again. The edit window says below its fields that it reads.
        ["App.Controller.LatestRead`1#Ask"] = _upkeep,
        // The list of fonts says that it is being read.
        ["App.Controller.FontList#Fill"] = new(
            Shows.OwnProgress,
            "Ui.Dialogs.FontBoxList#.ctor",
            "QPortico.Ui.Dialogs.FontBoxList::WaitingLine"
        ),
        ["App.Session.TerminalSession#Start"] = _connecting,
        ["App.Session.SshAttempt#Start"] = _connecting,
        // Sends what the user types.
        ["App.Session.SshAttempt#ServeAsync"] = _upkeep,
        // Waits for the last size of a burst.
        ["App.Session.SessionSize#Change"] = _upkeep,
        // Ends a screen update that takes too long.
        ["App.Session.UpdateHold#Allows"] = _upkeep,
        // Waits before the user is told that output is hidden.
        ["App.Session.HiddenOutputWatch#Wait"] = _upkeep,
        ["App.Controller.DriveCheck#Start"] = _upkeep,
        ["App.Controller.SettingsSaver#Save"] = _upkeep,
        ["App.Log.EventLoopWatchdog#Start"] = _upkeep,
        ["Launcher.ShutdownHook#Request"] = _upkeep,
        // Receives, sends and looks after the host for as long as the connection is open.
        ["Ssh.Client.Channels.Connection#Start"] = _upkeep,
        // Serves a program on the host. When it needs the user, a question shows.
        ["Ssh.Client.Channels.ForwardedAgent#Serve"] = _upkeep,
        // Steps of a login, which has its own display.
        ["Ssh.Client.Keys.KeyUnlock#RunAsync"] = _connecting,
        ["Ssh.Client.Keys.PpkDerivation#Derive"] = _connecting,
        ["Ssh.Client.Login.KerberosLogin#RunAsync"] = _connecting,
        // Reads the errors of the program that connects, for as long as it runs.
        ["Ssh.Client.Login.ProgramRun#.ctor"] = _upkeep,
        ["Ssh.Client.Login.SignerKeys#RunAsync"] = _connecting,
        ["Ssh.Client.Tunnels.Tunnel#Start"] = _upkeep,
        ["Ssh.Client.Tunnels.Tunnel#AcceptAsync"] = _upkeep,
        // Follows the keyboard layout of the X server.
        ["Ui.Platform.KeyboardLayout#Start"] = _upkeep,
    };

    private static readonly CompiledCall[] _calls = [.. Shipped.All.SelectMany(CompiledCode.Calls)];

    [Fact]
    public void Every_place_that_starts_a_task_is_listed() =>
        Assert.Equal(
            _sites.Keys.Order(StringComparer.Ordinal),
            _calls
                .Where(call => call.Target is _workers or _busyWork or _busyTask)
                .Select(call => call.Site)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void Each_listed_task_shows_what_the_list_says() =>
        Assert.Empty(
            _sites
                .Where(site =>
                    site.Value is { Call: { } call, From: { } from } && !Makes(from, call)
                )
                .Select(site => site.Key)
        );

    /// <summary>The check above fails for a method that does not make the call.</summary>
    [Fact]
    public void A_missing_call_is_noticed()
    {
        Assert.True(
            Makes("App.Controller.BusyWork#StartTask", "QPortico.App.View.BusyCounter::Raise")
        );
        Assert.False(
            Makes("App.Controller.SettingsSaver#Save", "QPortico.App.View.BusyCounter::Raise")
        );
    }

    private static bool Makes(string site, string target) =>
        _calls.Any(call => call.Site == site && call.Target == target);
}
