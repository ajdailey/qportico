namespace QPortico.Terminal.Engine;

/// <summary>
/// Gives the text and links that the cells of a row only name by a number. A number is valid with
/// the row it came with.
/// </summary>
internal interface IRowText
{
    /// <summary>Gives the code points of a cell's content.</summary>
    /// <param name="text">The content, which is not blank.</param>
    /// <param name="scalars">Room for the character and <see cref="Clusters.MostMarks"/> marks.</param>
    /// <returns>The number of code points.</returns>
    int Read(uint text, Span<int> scalars);

    /// <summary>Gives a link in the form <see cref="ILinkTable"/> defines; empty when unknown.</summary>
    /// <param name="number">The number in <see cref="CellStyle.Link"/>, not 0.</param>
    ReadOnlySpan<byte> Link(uint number);
}
