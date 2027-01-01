using Microsoft.Extensions.Logging;
using QPortico.Core.IO;
using QPortico.Core.Util.Os;

namespace QPortico.App.Config;

/// <summary>
/// Reads and writes <c>qportico.conf</c>, which several running programs can change. See <see cref="SettingsLines"/>
/// for its content.
/// </summary>
/// <param name="folder">The settings folder; the first save creates it.</param>
/// <param name="os">Creates the folder and file for the user's account only.</param>
/// <param name="log">Receives what could not be read or written.</param>
/// <param name="patience">The longest wait for another program that saves; null for the usual one.</param>
public sealed class SettingsStore(
    string folder,
    OsTraits os,
    ILogger log,
    TimeSpan? patience = null
)
{
    /// <summary>The file's name.</summary>
    public const string FileName = "qportico.conf";

    /// <summary>The name of the file that is locked while a file of the folder changes.</summary>
    public const string LockName = "settings.lock";

    private const int _maxBytes = 1024 * 1024;

    private readonly Lock _lock = new();
    private readonly string _path = Path.Combine(folder, FileName);
    private readonly SharedFile _file = new(
        Path.Combine(folder, FileName),
        Path.Combine(folder, LockName),
        _maxBytes,
        os,
        patience
    );

    /// <summary>The changes that could not be saved, which the next save repeats.</summary>
    private readonly List<Func<Settings, Settings>> _unsaved = [];

    private Settings _current = new();

    /// <summary>The settings as last loaded or changed.</summary>
    public Settings Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>Whether <see cref="Load"/> found a file of a newer version, which does not count.</summary>
    public bool IsNewer { get; private set; }

    /// <summary>Reads the file. One that is missing or cannot be read gives the defaults. Blocking.</summary>
    public Settings Load()
    {
        try
        {
            if (_file.Read() is { } content)
            {
                var settings = new SettingsLines(content, _path, log).Read();
                lock (_lock)
                {
                    _current = settings;
                }
            }
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log.LogWarning("Cannot read {File}, using the defaults: {Reason}", _path, e.Message);
            IsNewer = e is NewerSettingsException;
        }
        return Current;
    }

    /// <summary>
    /// Changes the settings as the file has them now, and saves them: another program can have changed it since
    /// <see cref="Load"/>. A file that cannot be used is first renamed, see <see cref="SharedFile.HeldFile.SetAside"/>.
    /// Concurrent changes are applied in turn. Callable from any thread.
    /// </summary>
    /// <param name="change">Returns the new settings from those in the file. After a failed save it runs again.</param>
    /// <returns>False when the file could not be written; the change still applies.</returns>
    public async Task<bool> UpdateAsync(Func<Settings, Settings> change)
    {
        // First, so that a change that throws is not kept for the next save.
        change(Current);
        try
        {
            // Not canceled at the exit: the wait for the lock is shorter than that for the workers.
            return await _file
                .HoldAsync(held => SaveAsync(held, change), CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Cannot save {File}: {Reason}", _path, e.Message);
            lock (_lock)
            {
                _unsaved.Add(change);
                _current = change(_current);
            }
            return false;
        }
    }

    private async Task<bool> SaveAsync(SharedFile.HeldFile held, Func<Settings, Settings> change)
    {
        var (lines, settings) = await ReadAsync(held).ConfigureAwait(false);
        Func<Settings, Settings>[] earlier;
        lock (_lock)
        {
            earlier = [.. _unsaved];
        }
        settings = earlier.Append(change).Aggregate(settings, (now, each) => each(now));
        lines.Write(settings);
        held.Write(lines.ToString());
        lock (_lock)
        {
            _unsaved.RemoveRange(0, earlier.Length);
            _current = _unsaved.Aggregate(settings, (now, each) => each(now));
        }
        return true;
    }

    private async Task<(SettingsLines Lines, Settings Settings)> ReadAsync(SharedFile.HeldFile held)
    {
        try
        {
            var lines = await held.ReadAsync().ConfigureAwait(false) is { } content
                ? new SettingsLines(content, _path, log)
                : new SettingsLines(_path, log);
            return (lines, lines.Read());
        }
        catch (Exception e)
            when (e is InvalidDataException
                || (e is IOException or UnauthorizedAccessException && !os.CanBeHeld(e))
            )
        {
            log.LogWarning(
                "Cannot use {File}, so it is now {Copy}: {Reason}",
                _path,
                held.SetAside(),
                e.Message
            );
            // Whether the user took an approval out of the damaged file is not known, so each is asked for again.
            var settings = Current with
            {
                Seen = default,
                AllowedRoutes = default,
                AllowedCommands = default,
            };
            return (new SettingsLines(_path, log), settings);
        }
    }
}
