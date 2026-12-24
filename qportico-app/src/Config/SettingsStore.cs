using Microsoft.Extensions.Logging;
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

    private readonly Lock _lock = new();
    private readonly string _path = Path.Combine(folder, FileName);
    private SortedDictionary<string, string> _values = new(StringComparer.Ordinal);
    private bool _keepInvalid;

    /// <summary>The settings as last loaded or changed.</summary>
    public Settings Current { get; private set; } = new();

    /// <summary>
    /// Reads the file. A missing file gives the defaults. So does one that cannot be read, which
    /// the next save first copies to <c>qportico.conf.invalid</c>.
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
                Choose("log.file", false, true, false)
            );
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
            try
            {
                if (_keepInvalid)
                {
                    File.Copy(_path, _path + ".invalid", overwrite: true);
                    _keepInvalid = false;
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

    private static string Text<T>(T value)
        where T : notnull => value.ToString()!.ToLowerInvariant();

    private SortedDictionary<string, string> Read()
    {
        if (new FileInfo(_path).Length > _maxBytes)
        {
            throw new InvalidDataException("the file is over 1 MiB");
        }
        var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(_path).Select(line => line.Trim()))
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
        log.LogWarning("Ignoring {Key}={Value} in {File}", key, text, _path);
        return fallback;
    }
}
