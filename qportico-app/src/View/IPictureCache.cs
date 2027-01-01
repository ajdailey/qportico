using QPortico.Core.Terminal;

namespace QPortico.App.View;

/// <summary>Holds what the view needs to draw the pictures of one terminal.</summary>
public interface IPictureCache
{
    /// <summary>
    /// Makes the pictures of a frame ready to draw. Call it before the frame goes to the UI thread, on a
    /// worker and one call at a time; a large picture takes tens of milliseconds. It does nothing while the
    /// terminal is hidden.
    /// </summary>
    /// <param name="frame">The next frame the view shows.</param>
    void Prepare(TerminalFrame frame);

    /// <summary>Frees everything for good. Call it on the UI thread when the session closes.</summary>
    void Close();
}
