namespace QPortico.Terminal.Engine;

/// <summary>The text and links of rows on a screen, from the terminal's tables.</summary>
/// <param name="clusters">The characters with combining marks.</param>
/// <param name="links">The links, if there are any.</param>
internal sealed class ScreenText(Clusters clusters, ILinkTable? links) : IRowText
{
    private uint[] _numbers = [];

    /// <inheritdoc/>
    public int Read(uint text, Span<int> scalars) => clusters.Read(text, scalars);

    /// <inheritdoc/>
    public ReadOnlySpan<byte> Link(uint number) => links == null ? [] : links.Read(number);

    /// <summary>
    /// Turns the numbers in a row, which belong to another text, into those of the tables. What
    /// does not fit a table is dropped; the characters stay.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="text">The text its numbers belong to.</param>
    /// <param name="isPlain">True to drop all marks and links.</param>
    internal void Adopt(Row row, RowText text, bool isPlain = false)
    {
        if (text.HasMarks)
        {
            Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
            foreach (ref var cell in row.Text)
            {
                if ((cell & CellText.Cluster) != 0)
                {
                    var count = text.Read(cell, scalars);
                    count = isPlain ? 1 : count;
                    cell = clusters.Restore(scalars[..count], cell & CellText.Flags);
                }
            }
        }
        if (text.Links == 0)
        {
            return;
        }
        // Each link is added once, however often the cells change between them.
        if (_numbers.Length < text.Links)
        {
            _numbers = new uint[Math.Max(text.Links, _numbers.Length * 2)];
        }
        for (var link = 1; link <= text.Links; link++)
        {
            _numbers[link - 1] = isPlain ? 0 : links?.Add(text.Link((uint)link)) ?? 0;
        }
        foreach (ref var style in row.Style)
        {
            if (style.Link != 0)
            {
                style = style with { Link = _numbers[style.Link - 1] };
            }
        }
    }
}
