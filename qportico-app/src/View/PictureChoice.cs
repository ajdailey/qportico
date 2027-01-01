using QPortico.Core.Terminal;

namespace QPortico.App.View;

/// <summary>Finds the picture that a command means.</summary>
public static class PictureChoice
{
    /// <summary>Returns the picture that shows in a cell, or null.</summary>
    /// <param name="frame">The frame, or null before the first.</param>
    /// <param name="column">The column.</param>
    /// <param name="row">The visible row.</param>
    public static TerminalPicture? At(TerminalFrame? frame, int column, int row)
    {
        foreach (var place in frame?.Pictures ?? [])
        {
            if (
                column >= place.Column
                && column < place.Column + place.Columns
                && row >= place.Row
                && row < place.Row + place.Rows
            )
            {
                return place.Picture;
            }
        }
        return null;
    }

    /// <summary>
    /// Returns the picture that reaches lowest on the screen, of several the one furthest right, or null. It is
    /// the one meant when nobody pointed at a picture.
    /// </summary>
    /// <param name="frame">The frame, or null before the first.</param>
    public static TerminalPicture? Lowest(TerminalFrame? frame) =>
        frame
            ?.Pictures.Where(place => place.Picture is not null)
            .OrderByDescending(place => place.Row + place.Rows)
            .ThenByDescending(place => place.Column + place.Columns)
            .Select(place => place.Picture)
            .FirstOrDefault();
}
