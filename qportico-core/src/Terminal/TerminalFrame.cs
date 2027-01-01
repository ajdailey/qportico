using System.Collections.Immutable;

namespace QPortico.Core.Terminal;

/// <summary>What a terminal shows at one moment. Immutable, so any thread may read it.</summary>
/// <param name="Size">The size of the screen.</param>
/// <param name="Cells">The cells, row by row.</param>
/// <param name="Cursor">The cursor.</param>
/// <param name="Foreground">The current default text color.</param>
/// <param name="Background">The current default background color.</param>
/// <param name="ScrollbackRows">The number of rows above the live screen.</param>
/// <param name="ScrollOffset">
/// The rows the view is scrolled back: 0 shows the live screen, <paramref name="ScrollbackRows"/>
/// the oldest row.
/// </param>
/// <param name="HasSelection">True when text is selected, also outside the visible rows.</param>
/// <param name="Modes">What the program in the terminal has switched on.</param>
public sealed record TerminalFrame(
    TerminalSize Size,
    ReadOnlyMemory<TerminalCell> Cells,
    TerminalCursor Cursor,
    Rgb Foreground,
    Rgb Background,
    int ScrollbackRows,
    int ScrollOffset,
    bool HasSelection,
    TerminalModes Modes
)
{
    /// <summary>The links of the visible cells; empty when there are none.</summary>
    public ImmutableArray<TerminalLink> Links { get; init; } = [];

    /// <summary>The colors of the underlines that have one of their own; empty when none has.</summary>
    public ImmutableArray<Rgb> LineColors { get; init; } = [];

    /// <summary>
    /// For each row, true when the terminal continued it in the next one. Empty when unknown.
    /// </summary>
    public ImmutableArray<bool> Wrapped { get; init; } = [];

    /// <summary>
    /// Where pictures show, from the top; empty when there are none. At most 1,024 places, and pictures of
    /// 16,777,216 pixels together: further pictures are null, and cells after the last place have only
    /// <see cref="TerminalStyle.Picture"/>.
    /// </summary>
    public ImmutableArray<PicturePlace> Pictures { get; init; } = [];

    /// <summary>
    /// True when a copy gives other text than the selected cells show, because the program changed
    /// them after the user selected them.
    /// </summary>
    public bool SelectionChanged { get; init; }

    /// <summary>
    /// Returns this frame with empty frames in place of its pictures, so that it does not keep their memory.
    /// </summary>
    public TerminalFrame WithoutPictures() =>
        Pictures.All(place => place.Picture is null)
            ? this
            : this with
            {
                Pictures = [.. Pictures.Select(place => place with { Picture = null })],
            };

    /// <summary>Returns a cell's link, or null.</summary>
    /// <param name="cell">A cell of this frame.</param>
    public TerminalLink? LinkOf(TerminalCell cell) => cell.Link == 0 ? null : Links[cell.Link - 1];

    /// <summary>Returns the color of a cell's underline.</summary>
    /// <param name="cell">A cell of this frame.</param>
    /// <param name="text">The color for an underline that has none of its own.</param>
    public Rgb LineColorOf(TerminalCell cell, Rgb text) =>
        cell.LineColor == 0 ? text : LineColors[cell.LineColor - 1];

    /// <summary>The cells of a row.</summary>
    /// <param name="row">The row, from 0 at the top.</param>
    public ReadOnlySpan<TerminalCell> Row(int row) =>
        Cells.Span.Slice(row * Size.Columns, Size.Columns);
}

/// <summary>One character cell, with its colors resolved.</summary>
/// <param name="Text">
/// The character, with its combining marks; null for a blank cell and for the second cell of a wide
/// character.
/// </param>
/// <param name="Width">
/// The columns the character takes: 1 or 2, or 0 for the second cell of a wide character.
/// </param>
/// <param name="Foreground">The text color, with inverse and dim applied.</param>
/// <param name="Background">The background color, with inverse applied.</param>
/// <param name="Style">How the text is drawn.</param>
/// <param name="Selected">True when the cell is in the selection.</param>
/// <param name="Link">The number of the cell's link in the frame, from 1; 0 for none.</param>
/// <param name="LineColor">
/// The number of the underline's color in the frame, from 1; 0 for the color of the text.
/// </param>
public readonly record struct TerminalCell(
    string? Text,
    byte Width,
    Rgb Foreground,
    Rgb Background,
    TerminalStyle Style,
    bool Selected,
    ushort Link = 0,
    ushort LineColor = 0
);

/// <summary>
/// A link the program put on text. Untrusted: check it, and show the address before opening it.
/// </summary>
/// <param name="Address">The address: printable ASCII without blanks, any scheme.</param>
/// <param name="Joined">
/// True when all cells with this link belong together; false when only adjacent ones do.
/// </param>
public sealed record TerminalLink(string Address, bool Joined);

/// <summary>How the text of a cell is drawn.</summary>
[Flags]
public enum TerminalStyle : ushort
{
    /// <summary>Plain.</summary>
    None = 0,

    /// <summary>Bold.</summary>
    Bold = 1,

    /// <summary>Italic.</summary>
    Italic = 2,

    /// <summary>Underlined, with one line unless a flag below names another shape.</summary>
    Underline = 4,

    /// <summary>Struck through.</summary>
    Strikethrough = 8,

    /// <summary>A line above.</summary>
    Overline = 16,

    /// <summary>The cell is in a match of the search.</summary>
    Match = 32,

    /// <summary>The cell is in the match found last; <see cref="Match"/> is set too.</summary>
    CurrentMatch = 64,

    /// <summary>
    /// The cell shows a part of a picture, see <see cref="TerminalFrame.Pictures"/>. It has no text.
    /// </summary>
    Picture = 128,

    /// <summary>The underline is two lines; <see cref="Underline"/> is set too, as with the next ones.</summary>
    DoubleUnderline = 256,

    /// <summary>The underline is a wave.</summary>
    CurlyUnderline = 512,

    /// <summary>The underline is dotted.</summary>
    DottedUnderline = 1024,

    /// <summary>The underline is dashed.</summary>
    DashedUnderline = 2048,
}

/// <summary>The cursor.</summary>
/// <param name="Column">The column, from 0.</param>
/// <param name="Row">The row, from 0 at the top of the visible rows.</param>
/// <param name="Visible">False when the program hides it or it is outside the visible rows.</param>
/// <param name="Shape">Its shape.</param>
/// <param name="Color">Its color.</param>
/// <param name="Blinking">True when the program asked for a blinking cursor.</param>
public readonly record struct TerminalCursor(
    int Column,
    int Row,
    bool Visible,
    CursorShape Shape,
    Rgb Color,
    bool Blinking = false
);

/// <summary>The shape of a cursor.</summary>
public enum CursorShape
{
    /// <summary>The whole cell.</summary>
    Block,

    /// <summary>A line under the cell.</summary>
    Underline,

    /// <summary>A line before the cell.</summary>
    Bar,
}

/// <summary>What the program in a terminal has switched on.</summary>
[Flags]
public enum TerminalModes
{
    /// <summary>Nothing.</summary>
    None = 0,

    /// <summary>The program receives mouse events, so a drag does not select.</summary>
    Mouse = 1,

    /// <summary>The program uses the second screen, which has no scrollback.</summary>
    AlternateScreen = 2,

    /// <summary>The program tells pasted text from typed text.</summary>
    BracketedPaste = 4,
}
