using Microsoft.Extensions.Logging;
using QPortico.App.About;
using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>Handles the Help menu and the warning marker. Runs on the UI thread.</summary>
internal sealed class HelpController
{
    private readonly IMainView _view;
    private readonly AppServices _services;
    private readonly BusyWork _work;
    private readonly Action<Action> _ifOpen;
    private readonly ILogger _log;

    /// <summary>Marks the debug log item and follows new warnings.</summary>
    internal HelpController(
        IMainView view,
        AppServices services,
        BusyWork work,
        Action<Action> ifOpen
    )
    {
        _view = view;
        _services = services;
        _work = work;
        _ifOpen = ifOpen;
        _log = services.Logs.CreateLogger<HelpController>();
        view.SetMark(CommandId.DebugLogFile, services.LogFile.IsOpen);
        services.Recent.Warned += MarkWarning;
    }

    /// <summary>Whether the debug log file is open.</summary>
    internal bool IsLogging => _services.LogFile.IsOpen;

    /// <summary>Stops following warnings; call it when the window has closed.</summary>
    internal void Detach() => _services.Recent.Warned -= MarkWarning;

    internal void Execute(CommandId command)
    {
        switch (command)
        {
            case CommandId.CommandLineOptions:
                _view.ShowText(
                    Messages.Get(UiText.CommandLineTitle),
                    Messages.Get(UiText.CliUsage),
                    atEnd: false
                );
                break;
            case CommandId.ShowLog:
                ShowLog();
                break;
            case CommandId.DebugLogFile:
                SwitchDebugLog(!IsLogging);
                break;
            case CommandId.OpenLogFolder:
                OpenFolder(_services.LogFile.Folder);
                break;
            case CommandId.OpenSettingsFolder:
                OpenFolder(_services.Location.Folder);
                break;
            case CommandId.ReportIssue:
                // The notice first: a failure to copy replaces it.
                _view.ShowNotice(Messages.Get(UiText.NoticeIssueDetails));
                _view.CopyText(Collect().Details(), NotCopied);
                OpenPage(AboutInfo.IssuesPage);
                break;
            case CommandId.CheckForUpdates:
                OpenPage(AboutInfo.ReleasesPage);
                break;
            case CommandId.About:
                Show(
                    "read-licenses",
                    _ => AboutInfo.Licenses(),
                    licenses => _view.ShowAbout(Collect(), licenses)
                );
                break;
        }
    }

    private AboutInfo Collect() => AboutInfo.Collect(_view.Toolkit, _services.Location);

    private void ShowLog()
    {
        var lines = _services.Recent.Snapshot();
        _view.ShowWarningMarker(false);
        _view.ShowText(
            Messages.Get(UiText.ShowLogTitle),
            lines.Count == 0
                ? Messages.Get(UiText.ShowLogEmpty)
                : string.Join(Environment.NewLine, lines),
            atEnd: true
        );
    }

    /// <summary>Opens or closes the debug log file and saves the choice.</summary>
    /// <param name="on">True to open it.</param>
    internal void SwitchDebugLog(bool on)
    {
        // The item shows the file's real state, so it stays as it was when the switch fails.
        _view.SetMark(CommandId.DebugLogFile, !on);
        _work.StartTask(
            "switch-debug-log",
            async _ =>
            {
                var notice = on ? OpenLog() : CloseLog();
                var open = _services.LogFile.IsOpen;
                await _services.Settings.UpdateAsync(settings =>
                    settings with
                    {
                        DebugLogFile = open,
                    }
                );
                return notice;
            },
            notice =>
                _ifOpen(() =>
                {
                    _view.SetMark(CommandId.DebugLogFile, _services.LogFile.IsOpen);
                    _view.ShowNotice(notice);
                })
        );
    }

    private string OpenLog()
    {
        try
        {
            var path = _services.LogFile.Open();
            _log.LogInformation("Writing the debug log in {File}", path);
            return Messages.Format(UiText.NoticeLogFileOn, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning("Cannot open the debug log file: {Reason}", e.Message);
            return Messages.Get(UiText.NoticeLogFileFailed);
        }
    }

    private string CloseLog()
    {
        _services.LogFile.Close();
        return Messages.Get(UiText.NoticeLogFileOff);
    }

    private void OpenFolder(string folder) =>
        Show(
            "create-folder",
            _ =>
            {
                try
                {
                    _services.Os.CreateOwnerOnlyFolder(folder);
                    return null;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    _log.LogWarning("Cannot create {Folder}: {Reason}", folder, e.Message);
                    return Messages.Format(UiText.NoticeFolderFailed, folder);
                }
            },
            (string? failure) =>
            {
                if (failure is null)
                {
                    _view.OpenFolder(folder, () => NotOpened(folder));
                }
                else
                {
                    _view.ShowNotice(failure);
                }
            }
        );

    private void OpenPage(Uri page) => _view.OpenPage(page, () => NotOpened(page.ToString()));

    private void NotOpened(string target) =>
        _ifOpen(() => _view.ShowNotice(Messages.Format(UiText.NoticeNotOpened, target)));

    private void NotCopied() =>
        _ifOpen(() => _view.ShowNotice(Messages.Get(UiText.NoticeNotCopied)));

    private void Show<T>(string name, Func<CancellationToken, T> work, Action<T> done) =>
        _work.Start(name, work, result => _ifOpen(() => done(result)));

    /// <summary>Called on the thread that logged the warning.</summary>
    private void MarkWarning() =>
        _services.Ui.Post("show-warning-marker", () =>
            _ifOpen(() => _view.ShowWarningMarker(true))
        );
}
