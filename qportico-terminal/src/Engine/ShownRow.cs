namespace QPortico.Terminal.Engine;

/// <summary>
/// One row as the user sees it, for frames and for copied text. A stored row can have another width
/// than the screen: cells past the screen's edge are left out, missing ones are blank.
/// </summary>
/// <param name="screen">The screen.</param>
internal sealed class ShownRow(Screen screen)
{
    private readonly RowView _view = new();

    /// <summary>The rows there are.</summary>
    internal RowSpace Rows { get; } = new(screen);

    /// <summary>The number of columns of the screen.</summary>
    internal int Columns => screen.Columns;

    /// <summary>The number of the row.</summary>
    internal long Number { get; private set; }

    /// <summary>The cells as they are stored, of any width.</summary>
    internal Row Cells => _view.Cells;

    /// <summary>What the cells refer to.</summary>
    internal IRowText Text => _view.Text;

    /// <summary>True when the text goes on in the next row.</summary>
    internal bool Continues { get; private set; }

    /// <summary>
    /// The number of cells that can hold text. In a row that goes on, neither the gap before a wide
    /// character counts nor the columns a narrower row does not have.
    /// </summary>
    internal int Length => Continues ? Cells.Columns - (Cells.HasGap ? 1 : 0) : Columns;

    /// <summary>The cell from which on all others are blank, because none of them is stored.</summary>
    internal int TextEnd =>
        Cells.TextAt(Cells.Used) == CellText.Blank ? Math.Min(Cells.Used, Columns) : Columns;

    /// <summary>Reads a row. It is valid until the terminal changes.</summary>
    /// <param name="number">The number of an existing row.</param>
    internal void Read(long number)
    {
        Rows.Read(number, _view);
        Number = number;
        Continues = Rows.Continues(number);
    }

    /// <summary>
    /// The content of a cell. A wide character that the screen's edge cuts is blank.
    /// </summary>
    /// <param name="column">The column, on the screen.</param>
    internal uint TextAt(int column)
    {
        var text = column < Cells.Columns ? Cells.TextAt(column) : CellText.Blank;
        return column == Columns - 1 && (text & CellText.Wide) != 0 ? CellText.Blank : text;
    }

    /// <summary>The style of a cell.</summary>
    /// <param name="column">The column, on the screen.</param>
    internal CellStyle StyleAt(int column) =>
        column < Cells.Columns ? Cells.StyleAt(column) : default;

    /// <summary>Tells whether a cell shows no character.</summary>
    /// <param name="column">The column, on the screen.</param>
    internal bool IsBlank(int column) =>
        TextAt(column) is CellText.Blank or (' ' | CellText.NarrowText)
        || (StyleAt(column).Attributes & CellAttributes.Hidden) != 0;
}
