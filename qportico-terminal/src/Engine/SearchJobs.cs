using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>
/// Hands out the jobs of a search, one at a time. A dropped job that still runs can stand beside the
/// current one, but not more, or a slow pattern under quick typing would take all processors.
/// </summary>
/// <param name="search">Looks for the next match.</param>
/// <param name="marks">Marks the frames.</param>
internal sealed class SearchJobs(TextSearch search, SearchMarks marks)
{
    /// <summary>The most jobs that did not come back.</summary>
    internal const int Most = 2;

    private readonly HashSet<SearchJob> _out = [];
    private SearchJob? _current;
    private bool _wasMarks;

    /// <summary>Gives the next job, or null when there is none now.</summary>
    internal ISearchJob? Take()
    {
        if (_current != null || _out.Count >= Most)
        {
            return null;
        }
        // In turn, so that neither endless output nor a long search holds up the other.
        _current = _wasMarks
            ? (SearchJob?)search.Take() ?? marks.Take()
            : (SearchJob?)marks.Take() ?? search.Take();
        _wasMarks = _current is MarkJob;
        if (_current != null)
        {
            _out.Add(_current);
        }
        return _current;
    }

    /// <summary>Takes a job back.</summary>
    /// <param name="job">The job.</param>
    /// <exception cref="ArgumentException">It is not out.</exception>
    /// <exception cref="InvalidOperationException">It is running.</exception>
    internal void Return(ISearchJob job)
    {
        if (job is not SearchJob own || !_out.Contains(own))
        {
            throw new ArgumentException(
                "The job is not from here or came back before.",
                nameof(job)
            );
        }
        own.Finish();
        _out.Remove(own);
        if (own != _current)
        {
            // It is of an earlier search.
            return;
        }
        _current = null;
        if (own is FindJob find)
        {
            search.Return(find);
        }
        else if (own is MarkJob mark)
        {
            marks.Return(mark);
        }
    }

    /// <summary>Drops the current job for another search.</summary>
    internal void Drop()
    {
        _current?.Drop();
        _current = null;
    }

    /// <summary>
    /// Drops the current job when it looks for a match: the user asks for another one, or the text
    /// moved away.
    /// </summary>
    internal void DropFind()
    {
        if (_current is FindJob)
        {
            Drop();
        }
    }
}
