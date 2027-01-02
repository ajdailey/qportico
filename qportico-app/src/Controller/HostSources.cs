using System.Globalization;
using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Controller;

/// <summary>
/// Says below the fields of the edit window where their values come from. The SSH configuration is read on a worker for
/// the address in the field, once the user has stopped typing. Runs on the UI thread.
/// </summary>
internal sealed class HostSources
{
    /// <summary>How long the user has to stop typing before the files are read.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);

    private readonly SessionServices _sessions;
    private readonly HostConfigReader _reader;
    private readonly LatestRead<HostSourceTexts> _latest;
    private IHostEditView? _window;

    internal HostSources(AppServices services, TimeProvider clock)
    {
        _sessions = services.Sessions;
        _reader = new HostConfigReader(
            services.Sessions,
            services.Os,
            services.Logs.CreateLogger<HostSources>(),
            new UserNameMask(services.Names)
        );
        _latest = new LatestRead<HostSourceTexts>(
            "read-host-sources",
            services.Workers,
            services.Ui,
            texts => _window?.ShowSources(texts),
            clock,
            Pause
        );
    }

    /// <summary>The lines of a window for a group: each of its hosts can have other values.</summary>
    internal static HostSourceTexts OfGroup { get; } =
        new("", Messages.Get(UiText.HostSourceOfGroup), Messages.Get(UiText.HostSourceOfGroup));

    /// <summary>Shows the sources for the fields of a host.</summary>
    /// <param name="form">The fields.</param>
    /// <param name="group">The chosen group; null for none.</param>
    /// <param name="window">Shows the lines.</param>
    internal void Find(HostEditForm form, HostGroup? group, IHostEditView window)
    {
        _window = window;
        var address = form.Address.Trim();
        if (!HostRules.IsAddress(address))
        {
            _latest.Forget();
            window.ShowSources(new("", "", ""));
            return;
        }
        var reading = Messages.Get(UiText.HostSourceReading);
        window.ShowSources(new("", reading, reading));
        var user = form.User.Trim();
        var port = Destination.ParsePort(form.Port.Trim());
        _latest.Ask(async stop =>
        {
            try
            {
                return await ReadAsync(
                        address,
                        new HostSettings(user.Length == 0 ? null : user, port),
                        group,
                        stop
                    )
                    .ConfigureAwait(false);
            }
            catch (ConfigException e)
            {
                var failure = Messages.Format(
                    UiText.HostSourceFailed,
                    HostTexts.Place(e, _sessions.Home)
                );
                return new("", failure, failure);
            }
        });
    }

    /// <summary>The window has closed.</summary>
    internal void Forget()
    {
        _window = null;
        _latest.Forget();
    }

    /// <summary>Decides for each field as if it were empty and the others as they are.</summary>
    private async Task<HostSourceTexts> ReadAsync(
        string address,
        HostSettings fields,
        HostGroup? group,
        CancellationToken stop
    )
    {
        var withoutUser = await BelowAsync(fields with { User = null }).ConfigureAwait(false);
        var withoutPort = await BelowAsync(fields with { Port = null }).ConfigureAwait(false);
        var host = withoutUser.Config.Host;
        var user = withoutUser.Resolver.User(withoutUser.Config, _sessions.LocalUser);
        var port = withoutPort.Resolver.Port(withoutPort.Config);
        var portText = port.Value.ToString(CultureInfo.InvariantCulture);
        return new(
            host.Equals(address, StringComparison.OrdinalIgnoreCase)
                ? ""
                : Messages.Format(UiText.HostSourceAddress, SessionTexts.Short(host)),
            HostTexts.Source(fields.User is not null, user, _sessions.Home),
            HostTexts.Source(fields.Port is not null, new(portText, port.Origin), _sessions.Home)
        );

        async Task<(HostResolver Resolver, HostConfig Config)> BelowAsync(HostSettings stated)
        {
            var resolver = new HostResolver(null, stated, group);
            var config = await _reader
                .ReadAsync(new Destination(address, resolver.StatedUser, resolver.StatedPort), stop)
                .ConfigureAwait(false);
            return (resolver, config);
        }
    }
}
