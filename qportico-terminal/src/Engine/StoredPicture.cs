using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>A picture that a cell or a row of the scrollback shows.</summary>
/// <param name="number">Its number.</param>
/// <param name="pixels">The pixels.</param>
/// <param name="cell">The size of a cell when the picture arrived.</param>
internal sealed class StoredPicture(uint number, DecodedPicture pixels, CellPixels cell)
{
    /// <summary>The number that its cells hold.</summary>
    internal uint Number => number;

    /// <summary>The pixels.</summary>
    internal DecodedPicture Pixels => pixels;

    /// <summary>The size of a cell when the picture arrived.</summary>
    internal CellPixels Cell => cell;

    /// <summary>
    /// The picture for frames, always the same object. Not before the picture is placed, because the pixels
    /// change until then.
    /// </summary>
    internal TerminalPicture Shown => field ??= new ShownPicture(pixels, cell);

    /// <summary>The cells on both screens that show it.</summary>
    internal int Cells { get; set; }

    /// <summary>The runs in the scrollback that show it.</summary>
    internal int Runs { get; set; }

    /// <summary>True when nothing shows it.</summary>
    internal bool IsUnused => (Cells | Runs) == 0;
}
