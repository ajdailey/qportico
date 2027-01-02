using System.Globalization;
using Microsoft.Extensions.Logging;
using QPortico.App.Theme;
using QPortico.Core.IO;

namespace QPortico.App.Config;

/// <summary>
/// The lines of <c>qportico.conf</c>: one <c>key=value</c> each, with <c>version=1</c>. A key it does not know is kept.
/// </summary>
internal sealed class SettingsLines
{
    private const string _version = "1";

    /// <summary>The most characters of a refused value in the log.</summary>
    private const int _loggedValue = 100;

    private readonly SortedDictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly string _path;
    private readonly ILogger _log;

    /// <summary>Whether nobody else could have written what was read.</summary>
    private readonly bool _isOwn;

    /// <summary>Makes an empty file.</summary>
    /// <param name="path">The file's path, for the log.</param>
    /// <param name="log">Receives the values that are refused.</param>
    internal SettingsLines(string path, ILogger log) => (_path, _log) = (path, log);

    /// <summary>Reads the content of a file.</summary>
    /// <param name="content">What was read.</param>
    /// <param name="path">The file's path, for the log.</param>
    /// <param name="log">Receives the values that are refused.</param>
    /// <exception cref="InvalidDataException">It is not a settings file of this version.</exception>
    internal SettingsLines(SharedContent content, string path, ILogger log)
        : this(path, log)
    {
        _isOwn = content.IsOwn;
        if (content.Doubt is { } doubt)
        {
            log.LogWarning("Cannot tell who can write {File}: {Reason}", path, doubt);
        }
        foreach (var line in content.ToText().Split('\n').Select(line => line.Trim()))
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            var split = line.IndexOf('=', StringComparison.Ordinal);
            if (split <= 0)
            {
                throw new InvalidDataException("a line has no key and value");
            }
            _values[line[..split].Trim()] = line[(split + 1)..].Trim();
        }
        var version = _values.GetValueOrDefault("version", "");
        if (version != _version)
        {
            throw int.TryParse(
                version,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var number
            )
            && number > 1
                ? new NewerSettingsException()
                : new InvalidDataException("the version is not " + _version);
        }
    }

    /// <summary>Returns the settings; a value that is missing or refused gives its default.</summary>
    internal Settings Read() =>
        new Settings(
            Choose("ui.theme", ThemeMode.System, Enum.GetValues<ThemeMode>()),
            Choose("log.file", false, true, false),
            Choose(
                "view.colors",
                ColorSchemes.FollowTheme,
                [ColorSchemes.FollowTheme, .. ColorSchemes.All.Select(scheme => scheme.Id)]
            ),
            new FontSettings(ReadFamily(), ReadPoints("font.size"), ReadPoints("font.zoom"))
        )
        {
            Pictures = Choose("view.pictures", true, true, false),
            LeftOptionAsAlt = Choose("keys.option.alt", false, true, false),
            PreviewIcon = Choose("taskbar.icon-only", false, true, false),
            Hosts = new HostPanelSettings
            {
                IsShown = Choose("hosts.panel", true, true, false),
                Width = ReadNumber(
                    "hosts.width",
                    HostPanelSettings.UsualWidth,
                    HostPanelSettings.Narrowest,
                    HostPanelSettings.Widest
                ),
                Closed = Parse("hosts.closed", ClosedGroups.Parse),
                KeepsRecent = Choose("hosts.recent", true, true, false),
            },
            Seen = Parse("config.seen", SeenHashes.Parse),
            AllowedRoutes = ReadAllowed("config.allowed", RouteHashes.Parse),
            AllowedCommands = ReadAllowed("commands.allowed", CommandHashes.Parse),
            Tunnel = new TunnelSettings(
                ReadNumber(
                    "tunnel.connections",
                    TunnelSettings.DefaultConnections,
                    TunnelSettings.FewestConnections,
                    TunnelSettings.MostConnections
                ),
                ReadNumber(
                    "tunnel.socks.seconds",
                    TunnelSettings.DefaultSocksSeconds,
                    TunnelSettings.FewestSocksSeconds,
                    TunnelSettings.MostSocksSeconds
                )
            ),
        };

    /// <summary>Puts settings into the lines. Keys it does not know stay.</summary>
    internal void Write(Settings settings)
    {
        _values["version"] = _version;
        _values["ui.theme"] = Text(settings.Theme);
        _values["log.file"] = Text(settings.DebugLogFile);
        _values["view.colors"] = settings.Colors;
        _values["view.pictures"] = Text(settings.Pictures);
        _values["keys.option.alt"] = Text(settings.LeftOptionAsAlt);
        _values["taskbar.icon-only"] = Text(settings.PreviewIcon);
        _values["hosts.panel"] = Text(settings.Hosts.IsShown);
        _values["hosts.width"] = Text(settings.Hosts.Width);
        _values["hosts.closed"] = settings.Hosts.Closed.ToString();
        _values["hosts.recent"] = Text(settings.Hosts.KeepsRecent);
        _values["config.seen"] = settings.Seen.ToString();
        _values["config.allowed"] = settings.AllowedRoutes.ToString();
        _values["commands.allowed"] = settings.AllowedCommands.ToString();
        _values["font.family"] = settings.Font.Family ?? "";
        _values["font.size"] = Text(settings.Font.Size);
        _values["font.zoom"] = Text(settings.Font.Zoom);
        _values["tunnel.connections"] = Text(settings.Tunnel.Connections);
        _values["tunnel.socks.seconds"] = Text(settings.Tunnel.SocksSeconds);
    }

    /// <summary>Returns the content of the file.</summary>
    public override string ToString() =>
        string.Concat(_values.Select(entry => $"{entry.Key}={entry.Value}\n"));

    private static string Text<T>(T value)
        where T : notnull =>
        Convert.ToString(value, CultureInfo.InvariantCulture)!.ToLowerInvariant();

    private T Choose<T>(string key, T fallback, params T[] choices)
        where T : notnull
    {
        if (!_values.TryGetValue(key, out var text))
        {
            return fallback;
        }
        foreach (var choice in choices)
        {
            if (Text(choice) == text)
            {
                return choice;
            }
        }
        Ignore(key, text);
        return fallback;
    }

    private int ReadPoints(string key) =>
        Choose(
            key,
            0,
            [
                0,
                .. Enumerable.Range(
                    FontSettings.Smallest,
                    FontSettings.Largest - FontSettings.Smallest + 1
                ),
            ]
        );

    private int ReadNumber(string key, int fallback, int least, int most) =>
        Choose(key, fallback, [.. Enumerable.Range(least, most - least + 1)]);

    private T Parse<T>(string key, Func<string, T?> parse)
        where T : struct
    {
        var text = _values.GetValueOrDefault(key, "");
        if (parse(text) is { } value)
        {
            return value;
        }
        Ignore(key, text);
        return default;
    }

    /// <summary>
    /// Reads what starts or connects without a question. Takes nothing from a file that another account can write: it
    /// could allow a command or a route of its own.
    /// </summary>
    private T ReadAllowed<T>(string key, Func<string, T?> parse)
        where T : struct
    {
        var text = _values.GetValueOrDefault(key, "");
        if (text.Length > 0 && !_isOwn)
        {
            _log.LogWarning("Ignoring {Key} in {File}: other accounts can write it", key, _path);
            return default;
        }
        if (parse(text) is { } allowed)
        {
            return allowed;
        }
        Ignore(key, "...");
        return default;
    }

    private string? ReadFamily()
    {
        const string key = "font.family";
        var family = _values.GetValueOrDefault(key, "");
        if (family.Length == 0)
        {
            return null;
        }
        if (FontSettings.IsFamily(family))
        {
            return family;
        }
        Ignore(key, family);
        return null;
    }

    private void Ignore(string key, string value) =>
        _log.LogWarning(
            "Ignoring {Key}={Value} in {File}",
            key,
            value.Length > _loggedValue ? value[.._loggedValue] : value,
            _path
        );
}
