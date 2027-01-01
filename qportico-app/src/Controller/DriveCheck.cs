using Microsoft.Extensions.Logging;
using QPortico.App.I18n;

namespace QPortico.App.Controller;

/// <summary>
/// Warns once at the start when a drive cannot keep the program's files from other accounts. The
/// program goes on.
/// </summary>
/// <param name="services">The folders, and the system that knows their drives.</param>
/// <param name="notice">Shows a text; called on the UI thread.</param>
internal sealed class DriveCheck(AppServices services, Action<string> notice)
{
    /// <summary>Starts the check on a worker, as a network drive can take long to answer.</summary>
    internal void Start() => services.Workers.TryStart("check-drives", _ =>
        {
            Check();
            return Task.CompletedTask;
        });

    private void Check()
    {
        string[] folders = [services.Location.Folder, Path.Combine(services.Sessions.Home, ".ssh")];
        var open = folders.Where(folder => !services.Os.StoresAccess(folder)).ToList();
        if (open.Count == 0)
        {
            return;
        }
        var names = string.Join(", ", open);
        services
            .Logs.CreateLogger<DriveCheck>()
            .LogWarning(
                "Other accounts may be able to read the files in {Folders}: the drive stores no access rights",
                names
            );
        services.Ui.Post("drive-notice", () =>
            notice(Messages.Format(UiText.NoticeNoAccessRights, names))
        );
    }
}
