using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.App.Controller;

/// <summary>
/// Opens a session from what the user typed: in the Connect dialog, which can save the host too, or on the command line.
/// Runs on the UI thread.
/// </summary>
/// <param name="view">Shows the dialog.</param>
/// <param name="services">The list of hosts.</param>
/// <param name="sessions">Opens the sessions.</param>
/// <param name="changes">Saves a host.</param>
internal sealed class ConnectController(
    IMainView view,
    AppServices services,
    SessionsController sessions,
    HostChanges changes
)
{
    /// <summary>
    /// Finds what a text means: the saved host with this name, or else a destination. Null when it is neither. A text
    /// with a user or port is never a name, see <see cref="HostRules.CheckName"/>.
    /// </summary>
    internal static HostRequest? Find(HostList list, string text)
    {
        if (list.Named(text) is { } host)
        {
            return HostRequest.Of(SavedTarget.Find(list, host.Id)!);
        }
        return Destination.Parse(text) is { } typed ? new HostRequest(typed) : null;
    }

    /// <summary>Opens the dialog.</summary>
    internal void Show() =>
        view.AskConnect(
            // Empty: a user or port here would win over the saved host and the configuration file.
            new ConnectForm("", "", ""),
            HostEditController.Groups(services.Hosts.Current.List),
            Submit
        );

    /// <summary>
    /// Reads the dialog. A user or port in the host field, as in <c>user@host:22</c>, goes
    /// before the other fields.
    /// </summary>
    /// <param name="fields">What the dialog has.</param>
    /// <param name="done">Takes the error to show, or null to close the dialog.</param>
    private void Submit(ConnectForm fields, Action<string?> done)
    {
        var user = fields.User.Trim();
        var host = fields.Host.Trim();
        services.Names.Add(user);
        services.Names.AddDestination(host);
        var list = services.Hosts.Current.List;
        if (Find(list, host) is not { } found)
        {
            done(Messages.Get(UiText.ConnectBadHost));
            return;
        }
        var number = fields.Port.Trim();
        var port = Destination.ParsePort(number);
        if (port is null && number.Length > 0)
        {
            done(Messages.Get(UiText.ConnectBadPort));
            return;
        }
        if (found.Typed.User is null && user.Length > 0 && !Destination.IsUser(user))
        {
            done(Messages.Get(UiText.ConnectBadUser));
            return;
        }
        var request = found with
        {
            Typed = new Destination(
                found.Typed.Host,
                found.Typed.User ?? (user.Length == 0 ? null : user),
                found.Typed.Port ?? port
            ),
        };
        if (fields.Save is not { } save)
        {
            done(null);
            sessions.Open(request);
            return;
        }
        Save(list, request, save, done);
    }

    /// <summary>Saves what was typed, not what the configuration file makes of it, and connects once it is saved.</summary>
    private void Save(HostList list, HostRequest request, SaveForm form, Action<string?> done)
    {
        var name = form.Name.Trim();
        var typed = request.Typed;
        UiText? reason =
            request.Saved is not null ? UiText.ConnectIsSaved
            : list.CheckHostName(name, null) is not NameProblem.None and var problem
                ? HostTexts.Problem(problem)
            : typed.User?.Contains(':', StringComparison.Ordinal) == true ? UiText.HostUserColon
            : typed.User is { } user && !HostRules.IsUser(user) ? UiText.ConnectBadUser
            : !HostRules.IsAddress(typed.Host) ? UiText.ConnectBadHost
            : null;
        if (reason is { } text)
        {
            done(Messages.Get(text));
            return;
        }
        var host = new SavedHost(HostList.NewId(), name, typed.Host)
        {
            GroupId = form.GroupId,
            Settings = new HostSettings(typed.User, typed.Port),
        };
        changes.Add(host, result =>
        {
            if (result != HostSave.Saved)
            {
                done(Messages.Get(HostTexts.Problem(result)));
                return;
            }
            done(null);
            sessions.Open(
                SavedTarget.Find(services.Hosts.Current.List, host.Id) is { } saved
                    ? HostRequest.Of(saved)
                    : request
            );
        });
    }
}
