using Microsoft.Extensions.Logging;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Controller;

/// <summary>
/// Reads the files behind the panel again on a worker: another program can have changed them. Call the members on the UI
/// thread.
/// </summary>
internal sealed class HostReader
{
    private readonly AppServices _services;
    private readonly ILogger _log;
    private readonly HostConfigReader _config;
    private readonly LatestRead<(ConfigNames? Names, ConfigException? Failure)> _files;
    private readonly LatestRead<(string Name, string Text)?> _detail;

    /// <summary>The selected name of the configuration file; null for another row.</summary>
    private string? _selected;

    /// <summary>Reads nothing yet.</summary>
    /// <param name="services">The files.</param>
    /// <param name="clock">Waits out a pause between two selected rows.</param>
    /// <param name="changed">Called after each read.</param>
    internal HostReader(AppServices services, TimeProvider clock, Action changed)
    {
        _services = services;
        _log = services.Logs.CreateLogger<HostReader>();
        _config = new HostConfigReader(
            services.Sessions,
            services.Os,
            _log,
            new UserNameMask(services.Names)
        );
        _files = new(
            "read-hosts",
            services.Workers,
            services.Ui,
            read =>
            {
                (Names, Failure) = (read.Names?.Names ?? [], read.Failure);
                changed();
                // The file can lead to another place now.
                AskDetail();
            },
            clock
        );
        _detail = new(
            "read-config-host",
            services.Workers,
            services.Ui,
            detail =>
            {
                Detail = detail;
                changed();
            },
            clock,
            HostSources.Pause
        );
    }

    /// <summary>The names of <c>~/.ssh/config</c>.</summary>
    internal IReadOnlyList<string> Names { get; private set; } = [];

    /// <summary>Why there are none; null when the file can be used.</summary>
    internal ConfigException? Failure { get; private set; }

    /// <summary>Where the selected name of the configuration file leads; null before it is known.</summary>
    internal (string Name, string Text)? Detail { get; private set; }

    /// <summary>Reads the three files.</summary>
    internal void Read() =>
        _files.Ask(async stop =>
        {
            _services.Hosts.Load();
            _services.RecentHosts.Load();
            try
            {
                var names = await _config.NamesAsync(stop).ConfigureAwait(false);
                if (names.Left > 0)
                {
                    _log.LogInformation(
                        "{Count} names of the SSH configuration do not show: they are no host names",
                        names.Left
                    );
                }
                return (names, null);
            }
            catch (ConfigException e)
            {
                // The log has the text, which can quote the file; the panel names the place alone.
                _log.LogWarning(
                    "Cannot read the names of the SSH configuration: {Reason}",
                    e.Message
                );
                return (null, e);
            }
        });

    /// <summary>Finds out where a name of the configuration file leads: evaluating all of them would take seconds.</summary>
    /// <param name="name">The name; null for another row.</param>
    internal void ReadDetail(string? name)
    {
        _selected = name;
        AskDetail();
    }

    private void AskDetail()
    {
        if (_selected is not { } name)
        {
            _detail.Forget();
            return;
        }
        _detail.Ask(async stop =>
        {
            try
            {
                var config = await _config
                    .ReadAsync(new Destination(name, null), stop)
                    .ConfigureAwait(false);
                return ((string, string)?)(name, Destination(config).ToString());
            }
            catch (ConfigException)
            {
                // The row of the file says so, or the session will.
                return null;
            }
        });
    }

    private Destination Destination(HostConfig config)
    {
        var resolver = new HostResolver(null, null, null);
        var port = resolver.Port(config).Value;
        return new Destination(
            config.Host,
            resolver.User(config, _services.Sessions.LocalUser).Value,
            port == SshTarget.DefaultPort ? null : port
        );
    }
}
