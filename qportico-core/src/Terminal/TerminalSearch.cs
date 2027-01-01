namespace QPortico.Core.Terminal;

/// <summary>
/// What to search for in a terminal. The words can be private, so <see cref="ToString"/> leaves them
/// out.
/// </summary>
/// <param name="Text">The text or the pattern, at most <see cref="MostText"/> characters.</param>
/// <param name="MatchCase">True to tell capital letters from small ones.</param>
/// <param name="WholeWord">
/// True when no letter, digit, mark or <c>_</c> may go on past an end of the match. For a pattern it
/// means <c>\b</c> before and after it.
/// </param>
/// <param name="IsPattern">
/// True for a regular expression in .NET's form. It sees one line at a time, a wrapped one whole.
/// </param>
public sealed record TerminalSearch(
    string Text,
    bool MatchCase = false,
    bool WholeWord = false,
    bool IsPattern = false
)
{
    /// <summary>The most characters of <see cref="Text"/>.</summary>
    public const int MostText = 256;

    /// <summary>Returns the options without the text.</summary>
    public override string ToString() =>
        $"{nameof(TerminalSearch)} {{ {nameof(MatchCase)} = {MatchCase}, {nameof(WholeWord)} = {WholeWord}, {nameof(IsPattern)} = {IsPattern} }}";
}

/// <summary>
/// A piece of work of a search, on copied text. It does not touch the emulator, so it can run while
/// that goes on.
/// </summary>
public interface ISearchJob
{
    /// <summary>
    /// Does the work, on any thread. It takes about 50 ms at most, with a slow pattern up to a second.
    /// </summary>
    /// <param name="cancel">Ends it early, without an exception. Return the job then too.</param>
    void Run(CancellationToken cancel);
}

/// <summary>Whether a search can begin.</summary>
public enum SearchStart
{
    /// <summary>It can.</summary>
    Ready,

    /// <summary>There is no text.</summary>
    Empty,

    /// <summary>The text is too long, or the repetitions of the pattern make it too large.</summary>
    TooLarge,

    /// <summary>The pattern is not a regular expression.</summary>
    Invalid,
}

/// <summary>Where to look for a match.</summary>
public enum SearchDirection
{
    /// <summary>Toward the newest row.</summary>
    Next,

    /// <summary>Toward the oldest row.</summary>
    Previous,
}

/// <summary>How far a search for one match is.</summary>
public enum SearchStatus
{
    /// <summary>None was begun.</summary>
    None,

    /// <summary>It is not finished.</summary>
    Searching,

    /// <summary>There is a match.</summary>
    Found,

    /// <summary>There is a match, beyond the end of the text; it can be the one from before.</summary>
    FoundPastEnd,

    /// <summary>There is no match.</summary>
    NotFound,

    /// <summary>
    /// The pattern takes too long for a line of the text, and the search ended there. There can be
    /// matches.
    /// </summary>
    TooSlow,

    /// <summary>A new width, the other screen or a reset moved the text away.</summary>
    Interrupted,
}
