using QPortico.Core.Terminal;

namespace QPortico.Terminal.Engine;

/// <summary>A placed picture for frames.</summary>
/// <param name="pixels">The pixels, which do not change any more.</param>
/// <param name="cell">The size of a cell when the picture arrived.</param>
internal sealed class ShownPicture(DecodedPicture pixels, CellPixels cell)
    : TerminalPicture(pixels.Width, pixels.Height, cell)
{
    /// <inheritdoc/>
    public override void CopyTo(Span<uint> target) => pixels.CopyTo(target);
}
