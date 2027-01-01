namespace QPortico.Terminal.Engine;

/// <summary>
/// One row to read, from the screen or from the scrollback. It is used again for the next row, so
/// that reading allocates nothing. It is valid until the terminal changes.
/// </summary>
internal sealed class RowView
{
    private readonly RowText _text = new();
    private Row _unpacked = new(0);

    /// <summary>
    /// The cells. An old row can be wider or narrower than the screen, see <see cref="Resizer"/>.
    /// Read their text and links through <see cref="Text"/>, not from the tables.
    /// </summary>
    internal Row Cells { get; private set; } = new(0);

    /// <summary>What the cells refer to.</summary>
    internal IRowText Text { get; private set; } = new RowText();

    /// <summary>The same as <see cref="Text"/> for a row of the scrollback; null for a live one.</summary>
    internal RowText? Unpacked => Text as RowText;

    /// <summary>Shows a row of the screen.</summary>
    /// <param name="row">The row, which is not copied.</param>
    /// <param name="text">The text its cells refer to.</param>
    internal void Show(Row row, IRowText text) => (Cells, Text) = (row, text);

    /// <summary>Shows a packed row.</summary>
    /// <param name="page">Its page.</param>
    /// <param name="number">Its number.</param>
    internal void Show(Page page, long number) => Show(page[number], page.Columns);

    /// <summary>Shows a packed row.</summary>
    /// <param name="packed">The row.</param>
    /// <param name="columns">Its width.</param>
    internal void Show(ReadOnlySpan<uint> packed, int columns)
    {
        if (_unpacked.Columns != columns)
        {
            _unpacked = new Row(columns);
        }
        PackedRow.Unpack(packed, _unpacked, _text);
        (Cells, Text) = (_unpacked, _text);
    }
}
