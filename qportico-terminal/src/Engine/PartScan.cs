namespace QPortico.Terminal.Engine;

/// <summary>The first and the last cell of a match; of a wide character, its first cell.</summary>
/// <param name="Start">The first cell.</param>
/// <param name="End">The last cell.</param>
internal readonly record struct TextMatch(TextPosition Start, TextPosition End);

/// <summary>
/// Goes through the matches that start in one part of a line, in order. Each takes whole cells, and
/// no cell is in two of them. It reads only a copy of the text.
/// </summary>
internal sealed class PartScan
{
    private readonly PartText _part;
    private readonly SearchQuery _query;
    private readonly TimeProvider _clock;
    private readonly long _started;

    /// <summary>Null when the text stays as it is.</summary>
    private readonly ComposedText? _composed;
    private readonly int _end;
    private int _at;

    /// <summary>Starts before the first match.</summary>
    /// <param name="part">The text.</param>
    /// <param name="query">What to find.</param>
    /// <param name="clock">Measures the time of the part.</param>
    internal PartScan(PartText part, SearchQuery query, TimeProvider clock)
    {
        (_part, _query, _clock) = (part, query, clock);
        _started = clock.GetTimestamp();
        _composed = ComposedText.Of(part.Text);
        (_at, _end) = (IndexOf(part.Start), IndexOf(part.End));
    }

    /// <summary>
    /// Looks once. The caller must see between two looks whether it has to stop, because a part can
    /// have thousands of matches that each look at all the text after them.
    /// </summary>
    /// <param name="found">The characters of the match in the part, or null when it was empty.</param>
    /// <returns>False when there is no further one.</returns>
    /// <exception cref="TimeoutException">
    /// The pattern took longer than <see cref="SearchQuery.Longest"/> for this part.
    /// </exception>
    internal bool Next(out Range? found)
    {
        found = null;
        if (_at >= _end)
        {
            return false;
        }
        if (_query.IsPattern && _clock.GetElapsedTime(_started) > SearchQuery.Longest)
        {
            throw new TimeoutException("A pattern took too long.");
        }
        var text = _composed == null ? _part.Text : _composed.Text;
        if (_query.Next(text, _at) is not { } match || match.Start.Value >= _end)
        {
            return false;
        }
        var end = match.End.Value;
        if (end == match.Start.Value)
        {
            _at = end + 1;
            return true;
        }
        var source = _composed?.Source(match) ?? match;
        found = source;
        _at = Math.Max(end, IndexOf(_part.EndOfCell(source.End.Value - 1)));
        return true;
    }

    private int IndexOf(int source) => _composed?.IndexOf(source) ?? source;
}
