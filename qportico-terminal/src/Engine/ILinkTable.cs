namespace QPortico.Terminal.Engine;

/// <summary>
/// The links of the cells on both screens. The rest of the engine moves a link between this table
/// and stored rows as bytes and does not look into them.
/// </summary>
internal interface ILinkTable
{
    /// <summary>Gives a link's address and id as bytes, at most a few kilobytes.</summary>
    /// <param name="number">The number in <see cref="CellStyle.Link"/>, not 0.</param>
    /// <returns>The bytes, valid until the table changes.</returns>
    ReadOnlySpan<byte> Read(uint number);

    /// <summary>
    /// Finds or adds a link. It frees no link, because rows can be in use that are not on a screen
    /// at this moment.
    /// </summary>
    /// <param name="link">What <see cref="Read"/> gave.</param>
    /// <returns>Its number, or 0 when the table is full.</returns>
    uint Add(ReadOnlySpan<byte> link);

    /// <summary>
    /// Frees the links that no cell uses and that new text would not get. The caller limits how often.
    /// </summary>
    /// <param name="screen">The screen.</param>
    void Sweep(Screen screen);
}
