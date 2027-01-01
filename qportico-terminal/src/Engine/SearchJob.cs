using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Looks for matches in copied parts, on any thread. The emulator reads the results after the job
/// came back.
/// </summary>
/// <param name="query">What to find.</param>
/// <param name="parts">The parts, in the order to look at them.</param>
/// <param name="clock">Measures <see cref="Longest"/>.</param>
internal abstract class SearchJob(SearchQuery query, List<PartText> parts, TimeProvider clock)
    : ISearchJob
{
    /// <summary>The time after which a job looks at no further part.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(50);

    private const int New = 0;
    private const int Running = 1;
    private const int Over = 2;

    private List<PartText> _parts = parts;
    private int _state;
    private int _isDropped;

    /// <summary>The parts; none after the job ended or was dropped.</summary>
    internal IReadOnlyList<PartText> Parts => _parts;

    /// <summary>The number of parts it looked at to the end.</summary>
    internal int Done { get; private set; }

    /// <summary>True when the pattern took too long for the part after those.</summary>
    internal bool IsTooSlow { get; private set; }

    /// <inheritdoc/>
    public void Run(CancellationToken cancel)
    {
        if (Interlocked.CompareExchange(ref _state, Running, New) != New)
        {
            return;
        }
        try
        {
            var started = clock.GetTimestamp();
            foreach (var part in _parts)
            {
                if (
                    Done > 0 && clock.GetElapsedTime(started) >= Longest
                    || !Look(part, new PartScan(part, query, clock), cancel)
                )
                {
                    break;
                }
                Done++;
            }
        }
        catch (TimeoutException)
        {
            // The state tells it. Another try could take as long.
            IsTooSlow = true;
        }
        finally
        {
            // The text goes as soon as nobody needs it.
            _parts = [];
            Interlocked.Exchange(ref _state, Over);
            ClearDropped();
        }
    }

    /// <summary>Ends the job for the emulator, whether it ran or not.</summary>
    /// <exception cref="InvalidOperationException">It is running.</exception>
    internal void Finish()
    {
        if (Interlocked.CompareExchange(ref _state, Over, New) == Running)
        {
            throw new InvalidOperationException("The job is still running.");
        }
        _parts = [];
    }

    /// <summary>Makes it stop after the current look and forget the text.</summary>
    internal void Drop()
    {
        Interlocked.Exchange(ref _isDropped, 1);
        if (Interlocked.CompareExchange(ref _state, Over, New) != Running)
        {
            _parts = [];
            ClearDropped();
        }
    }

    /// <summary>Looks at a part.</summary>
    /// <param name="part">The part.</param>
    /// <param name="scan">Its matches.</param>
    /// <param name="cancel">Ends the look.</param>
    /// <returns>False when the job ends there.</returns>
    /// <exception cref="TimeoutException">The pattern took too long.</exception>
    protected abstract bool Look(PartText part, PartScan scan, CancellationToken cancel);

    /// <summary>Forgets the results, which hold text.</summary>
    protected abstract void Clear();

    /// <summary>Tells whether to end before the next look.</summary>
    /// <param name="cancel">Ends the look.</param>
    protected bool IsStopped(CancellationToken cancel) =>
        cancel.IsCancellationRequested || Volatile.Read(ref _isDropped) != 0;

    private void ClearDropped()
    {
        if (Volatile.Read(ref _isDropped) != 0)
        {
            Clear();
        }
    }
}

/// <summary>Finds the first match from a place on, or the last one before it.</summary>
/// <param name="query">What to find.</param>
/// <param name="direction">Where to look.</param>
/// <param name="parts">The parts, in the order of the direction.</param>
/// <param name="from">For each part, the place.</param>
/// <param name="behind">The place after all of them, also after blank ones left out.</param>
/// <param name="clock">Measures the time.</param>
internal sealed class FindJob(
    SearchQuery query,
    SearchDirection direction,
    List<PartText> parts,
    List<TextPosition> from,
    TextPosition behind,
    TimeProvider clock
) : SearchJob(query, parts, clock)
{
    private readonly int _count = parts.Count;

    /// <summary>The match, or null.</summary>
    internal TextMatch? Match { get; private set; }

    /// <summary>The part of the match.</summary>
    internal PartText? Part { get; private set; }

    /// <summary>Where the search goes on; with a match, where it looked for it.</summary>
    internal TextPosition Next => Done < _count ? from[Done] : behind;

    /// <inheritdoc/>
    protected override bool Look(PartText part, PartScan scan, CancellationToken cancel)
    {
        var place = from[Done];
        TextMatch? last = null;
        while (true)
        {
            if (IsStopped(cancel))
            {
                return false;
            }
            if (!scan.Next(out var found))
            {
                break;
            }
            if (found is not { } range)
            {
                continue;
            }
            var match = part.MatchOf(range);
            if (match.Start < place)
            {
                last = match;
            }
            else
            {
                last = direction == SearchDirection.Next ? match : last;
                return !IsFound(last, part);
            }
        }
        return direction == SearchDirection.Next || !IsFound(last, part);
    }

    /// <inheritdoc/>
    protected override void Clear() => (Match, Part) = (null, null);

    private bool IsFound(TextMatch? match, PartText part)
    {
        (Match, Part) = match == null ? (null, null) : (match, part);
        return match != null;
    }
}

/// <summary>Finds all matches of the parts a frame shows.</summary>
/// <param name="query">What to find.</param>
/// <param name="parts">The parts.</param>
/// <param name="clock">Measures the time.</param>
internal sealed class MarkJob(SearchQuery query, List<PartText> parts, TimeProvider clock)
    : SearchJob(query, parts, clock)
{
    /// <summary>
    /// The characters of the matches, for each part it finished; null for one the pattern took too
    /// long for.
    /// </summary>
    internal List<(PartText Part, List<Range>? Found)> Marks { get; } = [];

    /// <inheritdoc/>
    protected override bool Look(PartText part, PartScan scan, CancellationToken cancel)
    {
        var marks = new List<Range>();
        try
        {
            while (!IsStopped(cancel))
            {
                if (!scan.Next(out var found))
                {
                    Marks.Add((part, marks));
                    return true;
                }
                if (found is { } range)
                {
                    marks.Add(range);
                }
            }
            return false;
        }
        catch (TimeoutException)
        {
            Marks.Add((part, null));
            throw;
        }
    }

    /// <inheritdoc/>
    protected override void Clear() => Marks.Clear();
}
