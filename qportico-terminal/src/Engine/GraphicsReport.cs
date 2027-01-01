namespace QPortico.Terminal.Engine;

/// <summary>
/// Answers what a program asks before it sends a picture: colors, largest size, and the size of the
/// screen and of a cell in pixels. With pictures off nothing here has an answer.
/// </summary>
/// <param name="screen">The screen.</param>
/// <param name="modes">Tells whether pictures show.</param>
/// <param name="pictures">Knows the size of a cell.</param>
/// <param name="replies">Answers.</param>
internal sealed class GraphicsReport(
    Screen screen,
    ModeSet modes,
    PicturePlacer pictures,
    Replies replies
)
{
    /// <summary>
    /// The registers that are told. More work, but a program that asks then sends less data.
    /// </summary>
    internal const int Registers = 256;

    private const char No = '\0';
    private const int Colors = 1;
    private const int Size = 2;
    private const int Read = 1;
    private const int Reset = 2;
    private const int Set = 3;
    private const int ReadMost = 4;
    private const int UnknownItem = 1;
    private const int UnknownAction = 2;
    private const int Failure = 3;

    /// <summary>Answers a control sequence that is a query for this class; others are ignored.</summary>
    /// <param name="name">The sequence.</param>
    /// <param name="parameters">The parameters.</param>
    internal void Control(SequenceName name, Parameters parameters)
    {
        if (!modes.ShowsPictures)
        {
            return;
        }
        var (first, second) = (parameters.Number(0), parameters.Number(1));
        switch (name)
        {
            case ('?', No, No, 'S'):
                Graphics(first, second, parameters.Number(2));
                break;
            // With a second value it is the size of the window, which is not told.
            case (No, No, No, 't') when (first, second) == (14, 0):
                var (width, height) = pictures.Cell.Of(new(screen.Columns, screen.Lines));
                replies.ScreenPixels(height, width);
                break;
            case (No, No, No, 't') when first == 16:
                replies.CellPixels(pictures.Cell.Height, pictures.Cell.Width);
                break;
        }
    }

    /// <summary>XTSMGRAPHICS. Setting has no effect; it succeeds for the value there is.</summary>
    private void Graphics(int item, int action, int value)
    {
        switch (item, action)
        {
            case (Colors, Read or Reset or ReadMost):
            case (Colors, Set) when value == Registers:
                replies.GraphicsColors(Registers);
                break;
            case (Size, Read or Reset):
                var (width, height) = pictures.Cell.Of(new(screen.Columns, screen.Lines));
                replies.GraphicsSize(
                    Math.Min(width, SixelCanvas.MostSide),
                    Math.Min(height, SixelCanvas.MostSide)
                );
                break;
            case (Size, ReadMost):
                replies.GraphicsSize(SixelCanvas.MostSide, SixelCanvas.MostSide);
                break;
            case (Colors or Size, Set):
                replies.GraphicsFailure(item, Failure);
                break;
            case (Colors or Size, _):
                replies.GraphicsFailure(item, UnknownAction);
                break;
            default:
                replies.GraphicsFailure(item, UnknownItem);
                break;
        }
    }
}
