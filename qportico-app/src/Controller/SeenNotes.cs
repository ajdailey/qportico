using QPortico.App.Config;

namespace QPortico.App.Controller;

/// <summary>
/// The notes about the computer's configuration file that the user has seen, also in an earlier run. A changed file
/// gives new ones. UI thread only.
/// </summary>
/// <param name="saved">The hashes in the settings.</param>
/// <param name="save">Saves a change of them. It gets the saved ones, which another program can have changed.</param>
internal sealed class SeenNotes(SeenHashes saved, Action<Func<SeenHashes, SeenHashes>> save)
{
    private SeenHashes _seen = saved;

    /// <summary>Whether a note was seen.</summary>
    /// <param name="once">Its <c>ConfigNote.Once</c>.</param>
    internal bool Contains(string once) => _seen.Contains(once);

    /// <summary>Notes that the user sees some.</summary>
    internal void Add(IEnumerable<string> once)
    {
        // One that is there already would move to the end, and be saved for nothing.
        string[] added = [.. once.Where(each => !Contains(each))];
        if (added.Length > 0)
        {
            _seen = With(_seen, added);
            save(now => With(now, added));
        }
    }

    private static SeenHashes With(SeenHashes seen, string[] added) =>
        added.Aggregate(seen, (all, each) => all.With(each));
}
