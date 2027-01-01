using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Marks the matches in a frame. It keeps the matches of the texts that showed last, and compares the
/// text of each frame with them, so a mark is never on other text and stays on text that only moved.
/// New text is copied for a <see cref="MarkJob"/> and has no marks until that comes back.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="search">What to search for, and the current match.</param>
/// <param name="parts">Cuts long lines.</param>
/// <param name="clock">Measures the time of a job.</param>
internal sealed class SearchMarks(
    Screen screen,
    TextSearch search,
    LineParts parts,
    TimeProvider clock
)
{
    /// <summary>The most characters of new text copied for a frame.</summary>
    internal const int MostCopied = 256 * 1024;

    /// <summary>
    /// The most characters kept with their matches, for a screen full of characters with marks. Text
    /// over it has no marks.
    /// </summary>
    internal const int MostKept = 4 * 1024 * 1024;

    /// <summary>The characters kept from which on those that do not show are forgotten.</summary>
    internal const int ManyKept = 256 * 1024;

    /// <summary>
    /// The jobs whose pattern can take too long. After them nothing new is marked until
    /// <see cref="Restore"/>, or output could keep a processor busy. One alone can come from a busy
    /// computer.
    /// </summary>
    internal const int MostSlow = 3;

    private readonly RowSpace _rows = new(screen);
    private readonly SearchText _text = new(screen);
    private readonly Dictionary<int, Known> _known = [];

    /// <summary>The new text of the last frame, by its hash.</summary>
    private readonly Dictionary<int, PartText> _new = [];
    private int _slow;

    /// <summary>The characters of the text kept with its matches, and some more for each part.</summary>
    internal int Kept { get; private set; }

    /// <summary>Forgets all matches, for another search.</summary>
    internal void Clear()
    {
        _known.Clear();
        _new.Clear();
        Kept = 0;
        Restore();
    }

    /// <summary>Tries text again that was too slow.</summary>
    internal void Restore()
    {
        _slow = 0;
        Forget(known => known.Found == null);
    }

    /// <summary>Marks the cells of a frame as far as their matches are known.</summary>
    /// <param name="cells">The cells, row by row.</param>
    /// <param name="top">The number of the first row.</param>
    internal void Mark(Span<TerminalCell> cells, long top)
    {
        if (search.Query == null)
        {
            return;
        }
        _new.Clear();
        foreach (var known in _known.Values)
        {
            known.IsShown = false;
        }
        var end = Math.Min(top + screen.Lines, _rows.End);
        var copied = 0;
        var part = parts.At(top);
        // A match can reach into this part from the one before it.
        for (part = part.IsCut ? parts.At(part.First - 1) : part; ; part = parts.At(part.End))
        {
            _text.Read(part);
            if (!_text.IsEmpty)
            {
                var hash = _text.Hash;
                if (_known.TryGetValue(hash, out var known))
                {
                    // Another text with this hash, by chance, has no marks.
                    if (_text.IsLike(known.Text))
                    {
                        known.IsShown = true;
                        Mark(cells, top, known.Found ?? []);
                    }
                }
                else if (_slow < MostSlow && copied < MostCopied && _new.TryAdd(hash, _text.Copy()))
                {
                    copied += _text.Text.Length;
                }
            }
            if (part.End >= end)
            {
                break;
            }
        }
        Forget();
    }

    /// <summary>Gives the new text of the last frame to a job.</summary>
    /// <returns>Null when there is none.</returns>
    internal MarkJob? Take()
    {
        if (search.Query is not { } query || _slow >= MostSlow || _new.Count == 0)
        {
            return null;
        }
        var job = new MarkJob(query, [.. _new.Values], clock);
        _new.Clear();
        return job;
    }

    /// <summary>Keeps what a finished job found.</summary>
    /// <param name="job">The job, which must be of this search.</param>
    internal void Return(MarkJob job)
    {
        _slow += job.IsTooSlow ? 1 : 0;
        foreach (var (text, found) in job.Marks)
        {
            _new.Remove(text.Hash);
            if (_known.Remove(text.Hash, out var other))
            {
                Kept -= Size(other.Text);
            }
            _known[text.Hash] = new Known(text, found) { IsShown = true };
            Kept += Size(text);
        }
    }

    /// <summary>Forgets text that does not show, when there is much.</summary>
    private void Forget()
    {
        if (Kept > ManyKept)
        {
            Forget(known => !known.IsShown);
        }
        if (Kept > MostKept)
        {
            _new.Clear();
        }
    }

    /// <summary>The characters, and about what the objects of a part take, for short lines.</summary>
    private static int Size(PartText text) => text.Text.Length + 64;

    private void Forget(Predicate<Known> isOld)
    {
        foreach (var (hash, known) in _known)
        {
            if (isOld(known))
            {
                _known.Remove(hash);
                Kept -= Size(known.Text);
            }
        }
    }

    private void Mark(Span<TerminalCell> cells, long top, List<Range> found)
    {
        foreach (var match in found)
        {
            var (start, end) = (match.Start.Value, match.End.Value);
            var isCurrent =
                search.Current == new TextMatch(_text.PositionOf(start), _text.PositionOf(end - 1));
            var mark = TerminalStyle.Match | (isCurrent ? TerminalStyle.CurrentMatch : 0);
            // By character, so the gap before a wide one is left out.
            for (var next = start; next < end; next++)
            {
                var (row, column) = _text.PositionOf(next);
                if (row < top || row >= top + screen.Lines)
                {
                    continue;
                }
                var at = (int)(row - top) * screen.Columns + column;
                for (var width = Math.Max((byte)1, cells[at].Width); width > 0; width--, at++)
                {
                    cells[at] = cells[at] with { Style = cells[at].Style | mark };
                }
            }
        }
    }

    private sealed class Known(PartText text, List<Range>? found)
    {
        internal PartText Text => text;

        /// <summary>The matches; null when the pattern took too long, which nobody tries again until
        /// <see cref="Restore"/>.</summary>
        internal List<Range>? Found => found;

        /// <summary>True when the last frame showed it, or none was composed since it came.</summary>
        internal bool IsShown { get; set; }
    }
}
