using Microsoft.Extensions.Logging;
using QPortico.App.Config;
using QPortico.App.View;
using QPortico.Core.Concurrency;

namespace QPortico.App.Controller;

/// <summary>
/// Saves changes on a worker, in the order they were made. Changes made while a save runs share the
/// next one. The user does not wait, so no busy cursor shows.
/// </summary>
/// <param name="workers">Runs the saves.</param>
/// <param name="ui">Posts a failure.</param>
/// <param name="settings">The settings.</param>
/// <param name="log">Receives an unexpected failure.</param>
/// <param name="failed">Called on the UI thread when a save failed.</param>
internal sealed class SettingsSaver(
    Workers workers,
    IUiDispatcher ui,
    SettingsStore settings,
    ILogger log,
    Action failed
)
{
    private readonly Lock _lock = new();
    private Func<Settings, Settings>? _pending;
    private bool _running;

    /// <summary>The settings with every change, also one that is not saved yet.</summary>
    internal Settings Latest
    {
        get
        {
            lock (_lock)
            {
                return field;
            }
        }
        // Inside the lock.
        private set;
    } = settings.Current;

    /// <summary>Saves a change. Callable from any thread.</summary>
    /// <param name="change">Returns the new settings from those it gets, and changes only what the user changed: it runs more than once, and on
    /// settings that another program saved.</param>
    internal void Save(Func<Settings, Settings> change)
    {
        lock (_lock)
        {
            try
            {
                Latest = change(Latest);
            }
            catch (Exception)
            {
                // The worker reports it.
            }
            var earlier = _pending;
            _pending = earlier is null ? change : current => change(earlier(current));
            if (!_running)
            {
                _running = workers.TryStart("save-settings", _ => SaveAllAsync());
            }
        }
    }

    private async Task SaveAllAsync()
    {
        while (true)
        {
            Func<Settings, Settings> change;
            lock (_lock)
            {
                if (_pending is null)
                {
                    _running = false;
                    return;
                }
                change = _pending;
                _pending = null;
            }
            if (!await TrySaveAsync(change).ConfigureAwait(false))
            {
                ui.Post("settings-not-saved", failed);
            }
        }
    }

    /// <summary>Saves; a failure of one change must not end the saving of later ones.</summary>
    private async Task<bool> TrySaveAsync(Func<Settings, Settings> change)
    {
        try
        {
            return await settings.UpdateAsync(change).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            log.LogError(e, "Saving the settings failed");
            return false;
        }
    }
}
