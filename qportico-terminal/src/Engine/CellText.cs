namespace QPortico.Terminal.Engine;

/// <summary>
/// The content of a cell in 32 bits. Bits 0 to 20 hold the code point, or the number of an entry in
/// <see cref="Clusters"/>. 0 is a cell nothing was written to; a written space differs from it.
/// </summary>
internal static class CellText
{
    /// <summary>A cell nothing was written to, or one that was erased.</summary>
    internal const uint Blank = 0;

    /// <summary>The bits of the code point or cluster number.</summary>
    internal const uint Value = 0x1F_FFFF;

    /// <summary><see cref="Value"/> is a cluster number.</summary>
    internal const uint Cluster = 1 << 21;

    /// <summary>The program wrote this cell.</summary>
    internal const uint Written = 1 << 22;

    /// <summary>A character of one column.</summary>
    internal const uint Narrow = 1 << 23;

    /// <summary>The first half of a character of two columns.</summary>
    internal const uint Wide = 1 << 24;

    /// <summary>The second half; it has no content of its own.</summary>
    internal const uint Second = 1 << 25;

    /// <summary>The bits that say how many columns the content takes.</summary>
    internal const uint Flags = Written | Narrow | Wide | Second;

    /// <summary>The flags of a character of one column.</summary>
    internal const uint NarrowText = Written | Narrow;

    /// <summary>The flags of a character of two columns.</summary>
    internal const uint WideText = Written | Wide;

    /// <summary>The second half of any character.</summary>
    internal const uint SecondText = Written | Second;
}
