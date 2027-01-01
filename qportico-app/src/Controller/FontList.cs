using Microsoft.Extensions.Logging;
using QPortico.App.Config;
using QPortico.App.View;
using QPortico.Core.Concurrency;
using QPortico.Core.Logging;

namespace QPortico.App.Controller;

/// <summary>
/// Finds the installed fixed-width fonts on a worker, and keeps them until the exit. The dialog shows that it goes on,
/// so there is no busy cursor.
/// </summary>
/// <param name="workers">Runs the work.</param>
/// <param name="ui">Posts the result.</param>
/// <param name="reader">Reads the fonts.</param>
/// <param name="log">Receives failures.</param>
internal sealed class FontList(
    Workers workers,
    IUiDispatcher ui,
    IFontReader reader,
    ILogger<FontList> log
)
{
    private IReadOnlyList<string>? _found;

    /// <summary>Gives the fonts to a dialog, at once when they are known. Call on the UI thread.</summary>
    /// <param name="dialog">The dialog. Its end stops the work.</param>
    internal void Fill(IPreferencesView dialog)
    {
        if (_found is { } known)
        {
            dialog.ShowFonts(known);
            return;
        }
        var isOpen = true;
        dialog.Ended += () => Volatile.Write(ref isOpen, false);
        var started = workers.TryStart("list-fonts", stop =>
        {
            IReadOnlyList<string>? found = null;
            try
            {
                found = Find(() => stop.IsCancellationRequested || !Volatile.Read(ref isOpen));
            }
            finally
            {
                ui.Post("list-fonts", () =>
                {
                    _found ??= found;
                    if (isOpen)
                    {
                        dialog.ShowFonts(found ?? []);
                    }
                });
            }
            return Task.CompletedTask;
        });
        if (!started)
        {
            dialog.ShowFonts([]);
        }
    }

    /// <summary>Measures every font, one after the other.</summary>
    /// <returns>Null when it was stopped.</returns>
    private List<string>? Find(Func<bool> isStopped)
    {
        var found = new List<string>();
        Exception? first = null;
        var failures = 0;
        foreach (
            var family in reader
                .Names()
                .Where(FontSettings.IsListed)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase)
        )
        {
            if (isStopped())
            {
                return null;
            }
            try
            {
                if (reader.IsFixedWidth(family))
                {
                    found.Add(family);
                }
            }
            catch (Exception e)
            {
                first ??= e;
                failures++;
            }
        }
        if (first is not null)
        {
            log.LogWarning(
                FailureText.Quiet(first),
                "{Count} fonts cannot be read and are not in the list of the preferences",
                failures
            );
        }
        return found;
    }
}
