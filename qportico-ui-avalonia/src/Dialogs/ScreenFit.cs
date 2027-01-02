using Avalonia;
using Avalonia.Controls;

namespace QPortico.Ui.Dialogs;

/// <summary>Keeps a window with the height of its content on the screen. Its content has to scroll.</summary>
internal static class ScreenFit
{
    /// <summary>The least height of a title bar. A system that draws it itself can leave its size unknown.</summary>
    internal const double TitleBar = 40;

    /// <summary>Limits the height to the working area of the owner's screen. Call it before the window opens.</summary>
    /// <param name="window">The window.</param>
    /// <param name="owner">Its owner.</param>
    internal static void Limit(Window window, Window owner)
    {
        if (Area(owner) is not { } area)
        {
            return;
        }
        var frame = Math.Max(TitleBar, (owner.FrameSize?.Height ?? 0) - owner.ClientSize.Height);
        window.MaxHeight = Math.Max(
            window.MinHeight,
            Math.Floor(area.Height / owner.DesktopScaling - frame)
        );
        // A text that comes later makes it grow downward.
        window.SizeChanged += (_, _) => MoveUp(window, frame);
    }

    private static void MoveUp(Window window, double frame)
    {
        if (!window.IsVisible || Area(window) is not { } area)
        {
            return;
        }
        var height = (int)Math.Ceiling((window.ClientSize.Height + frame) * window.DesktopScaling);
        var top = Math.Max(area.Y, area.Bottom - height);
        if (window.Position.Y > top)
        {
            window.Position = window.Position.WithY(top);
        }
    }

    private static PixelRect? Area(Window window) =>
        (window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary)?.WorkingArea;
}
