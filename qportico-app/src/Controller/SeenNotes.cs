using QPortico.App.Config;

namespace QPortico.App.Controller;

/// <summary>
/// The notes about the computer's configuration file that the user has seen, also in an earlier run. A changed file
/// gives new ones. UI thread only.
/// </summary>
/// <param name="saved">The hashes in the settings.</param>
/// <param name="save">Saves them.</param>
internal sealed class SeenNotes(SeenHashes saved, Action<SeenHashes> save)
{
    private SeenHashes _seen = saved;

    /// <summary>Whether a note was seen.</summary>
    /// <param name="once">Its <c>ConfigNote.Once</c>.</param>
    internal bool Contains(string once) => _seen.Contains(once);

    /// <summary>Notes that the user sees some.</summary>
    internal void Add(IEnumerable<string> once)
    {
        // One that is there already would move to the end, and be saved for nothing.
        var now = once.Where(each => !Contains(each))
            .Aggregate(_seen, (seen, each) => seen.With(each));
        if (now != _seen)
        {
            _seen = now;
            save(now);
        }
    }
}
