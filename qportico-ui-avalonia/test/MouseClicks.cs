using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;

namespace QPortico.Ui.Tests;

/// <summary>
/// Several clicks in one place, with the time between them given. The headless platform stamps an
/// event with the time at which it is sent. On a busy computer two clicks are then more than the
/// 500 ms of a double click apart. A real platform stamps it with the time of the click.
/// </summary>
internal static class MouseClicks
{
    /// <summary>Clicks with the left button.</summary>
    /// <param name="window">The window.</param>
    /// <param name="place">The place in the window.</param>
    /// <param name="count">The clicks.</param>
    /// <param name="apart">The milliseconds between two of them.</param>
    internal static void Click(this TopLevel window, Point place, int count, uint apart = 100)
    {
        var platform = window.PlatformImpl!;
        var input = platform.Input;
        ulong? start = null;
        var elapsed = 0ul;
        platform.Input = e =>
        {
            if (e is RawPointerEventArgs)
            {
                start ??= e.Timestamp;
                e.Timestamp = start.Value + elapsed;
            }
            input?.Invoke(e);
        };
        try
        {
            for (var click = 0; click < count; click++)
            {
                window.MouseDown(place, MouseButton.Left);
                window.MouseUp(place, MouseButton.Left);
                elapsed += apart;
            }
        }
        finally
        {
            platform.Input = input;
        }
    }
}
