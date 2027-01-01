using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Looks for one match after the other. It keeps rows by their numbers, copies some text for each
/// <see cref="FindJob"/> and checks what comes back against the text there is then.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="view">The view, which moves to a match that does not show.</param>
/// <param name="parts">Cuts long lines.</param>
/// <param name="clock">Ends the copying.</param>
internal sealed class TextSearch(Screen screen, Viewport view, LineParts parts, TimeProvider clock)
{
    /// <summary>The time after which no further part is copied for a job.</summary>
    internal static readonly TimeSpan Copying = TimeSpan.FromMilliseconds(2);

    /// <summary>The characters after which no further part is copied for a job.</summary>
    internal const int MostCopied = 256 * 1024;

    /// <summary>
    /// How often a search looks again at a match whose text changed meanwhile. Without a limit, output
    /// that changes one line all the time would keep it running.
    /// </summary>
    internal const int MostAgain = 3;

    private readonly RowSpace _rows = new(screen);
    private readonly SearchText _text = new(screen);
    private SearchDirection _direction;
    private int _switches;
    private int _again;

    /// <summary>Where the search started, and where it ends after it went on at the other end.</summary>
    private TextPosition _origin;

    /// <summary>The first cell to look at, or for <c>Previous</c> the one after the last.</summary>
    private TextPosition _at;

    /// <summary>The row after the last one when the search started; later output is left out.</summary>
    private long _end;
    private bool _isPastEnd;

    /// <summary>What to search for, or null.</summary>
    internal SearchQuery? Query { get; private set; }

    /// <summary>
    /// The match found last. Its text can have changed since, so only its place counts.
    /// </summary>
    internal TextMatch? Current { get; private set; }

    /// <summary>How far it is.</summary>
    internal SearchStatus Status { get; private set; }

    private TextPosition First => new(_rows.First, 0);

    /// <summary>Sets what to search for.</summary>
    /// <param name="query">The query, or null to end the search.</param>
    internal void Start(SearchQuery? query)
    {
        (Query, Current) = (query, null);
        Status = SearchStatus.None;
    }

    /// <summary>Begins to look for a match.</summary>
    /// <param name="direction">Where to look.</param>
    internal void Find(SearchDirection direction)
    {
        if (Query == null)
        {
            return;
        }
        var (top, end) = (view.Top, view.Top + screen.Lines);
        var shown =
            Current is { } current && current.End.Row >= top && current.Start.Row < end
                ? Current
                : null;
        _origin =
            direction == SearchDirection.Next
                ? shown is { } last
                    ? last.End with
                    {
                        Column = last.End.Column + 1,
                    }
                    : new TextPosition(top, 0)
                : shown?.Start ?? new TextPosition(end, 0);
        (_direction, _at, _end) = (direction, _origin, _rows.End);
        (_isPastEnd, _again) = (false, 0);
        _switches = screen.Switches;
        Status = SearchStatus.Searching;
    }

    /// <summary>Copies the next parts for a job. A job can have none, when they are blank.</summary>
    /// <returns>Null when no search is running.</returns>
    internal FindJob? Take()
    {
        if (Status != SearchStatus.Searching)
        {
            return null;
        }
        var started = clock.GetTimestamp();
        var (copies, from) = (new List<PartText>(), new List<TextPosition>());
        Settle();
        var at = _at;
        for (var copied = 0; copied < MostCopied && IsInRange(at); )
        {
            var isDown = _direction == SearchDirection.Next;
            var part = parts.At(isDown || at.Column > 0 ? at.Row : at.Row - 1);
            _text.Read(part);
            if (!_text.IsEmpty)
            {
                copies.Add(_text.Copy());
                from.Add(at);
                copied += _text.Text.Length;
            }
            at = new TextPosition(isDown ? part.End : part.First, 0);
            if (clock.GetElapsedTime(started) >= Copying)
            {
                break;
            }
        }
        return new FindJob(Query!, _direction, copies, from, at, clock);
    }

    /// <summary>Goes on with what a finished job found.</summary>
    /// <param name="job">The job, which must be of this search for a match.</param>
    internal void Return(FindJob job)
    {
        if (job.IsTooSlow)
        {
            Status = SearchStatus.TooSlow;
            return;
        }
        _at = job.Next;
        if (job is { Match: { } match, Part: { } part })
        {
            if (IsThere(part))
            {
                Show(match);
                return;
            }
            if (_again++ >= MostAgain)
            {
                if (match.Start.Row >= _rows.First && match.End.Row < _rows.End)
                {
                    Show(match);
                    return;
                }
                _at = new TextPosition(
                    _direction == SearchDirection.Next ? part.Part.End : part.Part.First,
                    0
                );
            }
        }
        Settle();
        if (!IsInRange(_at))
        {
            Status = SearchStatus.NotFound;
        }
    }

    /// <summary>
    /// Adapts to what output or a new size changed. Call it after each, before any other member.
    /// </summary>
    /// <param name="isMoved">True when a new width gave the text other rows.</param>
    internal void Follow(bool isMoved = false)
    {
        if (isMoved || _switches != screen.Switches)
        {
            Current = null;
            _switches = screen.Switches;
            if (Status == SearchStatus.Searching)
            {
                Status = SearchStatus.Interrupted;
            }
        }
        if (Current is { } match && (match.Start.Row < _rows.First || match.End.Row >= _rows.End))
        {
            Current = null;
        }
    }

    /// <summary>Moves the place to rows there are, and once to the other end.</summary>
    private void Settle()
    {
        var end = new TextPosition(_rows.End, 0);
        _at =
            _at < First ? First
            : end < _at ? end
            : _at;
        if (!_isPastEnd && !IsInRange(_at))
        {
            (_at, _isPastEnd) = (_direction == SearchDirection.Next ? First : end, true);
        }
    }

    /// <summary>Tells whether there is text to look at on this side of the other end.</summary>
    private bool IsInRange(TextPosition at) =>
        _direction == SearchDirection.Next
            ? at.Row < _rows.End && (_isPastEnd ? at < _origin : at.Row < _end)
            : First < at && (!_isPastEnd || _origin < at);

    /// <summary>Tells whether a part still has the text of a copy.</summary>
    private bool IsThere(PartText copy)
    {
        var part = copy.Part;
        if (part.First < _rows.First || part.End > _rows.End || parts.At(part.First) != part)
        {
            return false;
        }
        _text.Read(part);
        return _text.IsLike(copy);
    }

    private void Show(TextMatch match)
    {
        Current = match;
        var (first, last) = (match.Start.Row, match.End.Row);
        if (first < view.Top || last >= view.Top + screen.Lines)
        {
            // In the middle, with the text around it.
            view.ScrollTo((int)Math.Clamp(_rows.Live - first + screen.Lines / 2, 0, int.MaxValue));
        }
        Status = _isPastEnd ? SearchStatus.FoundPastEnd : SearchStatus.Found;
    }
}
