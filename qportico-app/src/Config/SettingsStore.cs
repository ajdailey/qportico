using System.Globalization;
using Microsoft.Extensions.Logging;
using QPortico.App.Theme;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;

namespace QPortico.App.Config;

/// <summary>
/// Reads and writes <c>qportico.conf</c>: one <c>key=value</c> per line, with <c>version=1</c>. A
/// key it does not know is kept. Blocking; call it on a worker once the window is open.
/// </summary>
/// <param name="folder">The settings folder; the first save creates it.</param>
/// <param name="os">Creates the folder and file for the user's account only.</param>
/// <param name="log">Receives what could not be read or written.</param>
public sealed class SettingsStore(string folder, OsTraits os, ILogger log)
{
    /// <summary>The file's name.</summary>
    public const string FileName = "qportico.conf";

    private const string _version = "1";
    private const long _maxBytes = 1024 * 1024;

    /// <summary>The most characters of a refused value in the log.</summary>
    private const int _loggedValue = 100;

    private readonly Lock _lock = new();
    private readonly string _path = Path.Combine(folder, FileName);
    private SortedDictionary<string, string> _values = new(StringComparer.Ordinal);
    private bool _keepInvalid;

    /// <summary>Whether nobody else could have written what was read.</summary>
    private bool _isOwn;

    /// <summary>The settings as last loaded or changed.</summary>
    public Settings Current { get; private set; } = new();

    /// <summary>
    /// Reads the file. A missing file gives the defaults. So does one that cannot be read, which
    /// the next save first renames to <c>qportico.conf.invalid</c>.
    /// </summary>
    public Settings Load()
    {
        lock (_lock)
        {
            try
            {
                _values = Read();
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // The first start.
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                log.LogWarning(
                    "Cannot read {File}, using the defaults: {Reason}",
                    _path,
                    e.Message
                );
                _keepInvalid = true;
            }
            Current = new Settings(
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
                Seen = ReadSeen(),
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
            return Current;
        }
    }

    /// <summary>Changes the settings and saves them. Concurrent changes are applied in turn.</summary>
    /// <param name="change">Returns the new settings from the current ones.</param>
    /// <returns>False when the file could not be written; the change still applies.</returns>
    public bool Update(Func<Settings, Settings> change)
    {
        lock (_lock)
        {
            Current = change(Current);
            _values["version"] = _version;
            _values["ui.theme"] = Text(Current.Theme);
            _values["log.file"] = Text(Current.DebugLogFile);
            _values["view.colors"] = Current.Colors;
            _values["view.pictures"] = Text(Current.Pictures);
            _values["keys.option.alt"] = Text(Current.LeftOptionAsAlt);
            _values["taskbar.icon-only"] = Text(Current.PreviewIcon);
            _values["config.seen"] = Current.Seen.ToString();
            _values["config.allowed"] = Current.AllowedRoutes.ToString();
            _values["commands.allowed"] = Current.AllowedCommands.ToString();
            _values["font.family"] = Current.Font.Family ?? "";
            _values["font.size"] = Text(Current.Font.Size);
            _values["font.zoom"] = Text(Current.Font.Zoom);
            _values["tunnel.connections"] = Text(Current.Tunnel.Connections);
            _values["tunnel.socks.seconds"] = Text(Current.Tunnel.SocksSeconds);
            try
            {
                if (_keepInvalid)
                {
                    KeepInvalid();
                }
                var lines = _values.Select(entry => $"{entry.Key}={entry.Value}\n");
                AtomicFile.Write(_path, string.Concat(lines), os);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("Cannot save {File}: {Reason}", _path, e.Message);
                return false;
            }
        }
    }

    private void KeepInvalid()
    {
        try
        {
            os.MoveFile(_path, _path + ".invalid", OsTraits.Patience);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            // The user deleted it, so there is nothing to keep.
        }
        _keepInvalid = false;
    }

    private static string Text<T>(T value)
        where T : notnull =>
        Convert.ToString(value, CultureInfo.InvariantCulture)!.ToLowerInvariant();

    private SortedDictionary<string, string> Read()
    {
        var text = ReadText();
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text.Split('\n').Select(line => line.Trim()))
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
            values[line[..split].Trim()] = line[(split + 1)..].Trim();
        }
        return values.GetValueOrDefault("version") == _version
            ? values
            : throw new InvalidDataException("the version is not " + _version);
    }

    private string ReadText()
    {
        using var file = os.OpenExisting(_path, FileAccess.Read, FileShare.Read);
        _isOwn = IsOwn(file);
        // One byte more than the file says, so a device or a growing file ends the read too.
        var bytes = new byte[Math.Min(file.Length, _maxBytes) + 1];
        var length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length == bytes.Length)
        {
            throw new InvalidDataException("the file is over 1 MiB or changes during the read");
        }
        using var reader = new StreamReader(new MemoryStream(bytes, 0, length));
        return reader.ReadToEnd();
    }

    private bool IsOwn(FileStream file)
    {
        try
        {
            return os.WritersOf(file) == OtherWriters.None;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Cannot tell who can write {File}: {Reason}", _path, e.Message);
            return false;
        }
    }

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

    private SeenHashes ReadSeen()
    {
        const string key = "config.seen";
        var text = _values.GetValueOrDefault(key, "");
        if (SeenHashes.Parse(text) is { } seen)
        {
            return seen;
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
            log.LogWarning("Ignoring {Key} in {File}: other accounts can write it", key, _path);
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
        log.LogWarning(
            "Ignoring {Key}={Value} in {File}",
            key,
            value.Length > _loggedValue ? value[.._loggedValue] : value,
            _path
        );
}
