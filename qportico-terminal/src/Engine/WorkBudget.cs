namespace QPortico.Terminal.Engine;

/// <summary>
/// Counts the cells copied or cleared, because a sequence of a few bytes can change the whole
/// screen. When the budget is spent, the parser returns and its caller can cancel.
/// </summary>
/// <param name="limit">The cells per write.</param>
internal sealed class WorkBudget(int limit = WorkBudget.Limit)
{
    /// <summary>
    /// The cells per write, unless a test sets fewer. They take 10 ms or less, and so stay small
    /// beside the largest sequence.
    /// </summary>
    internal const int Limit = 2_000_000;

    /// <summary>What moving or erasing a whole row counts as.</summary>
    internal const int Row = 8;

    /// <summary>
    /// What a row counts as, beside its cells, when it is stored in the scrollback or only a part of
    /// it moves.
    /// </summary>
    internal const int SlowRow = 32;

    /// <summary>What looking for the link of a run of cells counts as when its row is stored.</summary>
    internal const int StoredLink = 16;

    /// <summary>What a column counts as when cells move within a row.</summary>
    internal const int Edit = 2;

    /// <summary>What a repeated character counts as.</summary>
    internal const int Repeated = 4;

    /// <summary>What finding a link counts as, for the hash of its address.</summary>
    internal const int Link = 500;

    /// <summary>What the start of a picture counts as, for its registers.</summary>
    internal const int Picture = 1000;

    /// <summary>What memory for a tile of a picture counts as.</summary>
    internal const int Tile = 2000;

    /// <summary>The painted pixels of a picture that count as one cell.</summary>
    internal const int PixelsPerCell = 8;

    /// <summary>What reading a row of pixels in a cell counts as.</summary>
    internal const int PixelRow = 4;

    /// <summary>What finding the picture of a run of cells counts as.</summary>
    internal const int PictureRun = 3;

    /// <summary>What looking for painted pixels in a cell counts as.</summary>
    internal const int PictureCell = 4;

    /// <summary>The cells since <see cref="Restore"/>.</summary>
    internal long Done { get; private set; }

    /// <summary>True when no more work should follow.</summary>
    internal bool IsSpent => Done >= limit;

    /// <summary>Counts work, before or after it is done.</summary>
    /// <param name="cells">The cells.</param>
    internal void Add(int cells) => Done += cells;

    /// <summary>Makes the whole budget available again.</summary>
    internal void Restore() => Done = 0;
}
