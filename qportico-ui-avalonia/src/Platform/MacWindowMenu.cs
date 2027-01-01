using Avalonia.Controls;
using Avalonia.Input;
using QPortico.App.I18n;

namespace QPortico.Ui.Platform;

/// <summary>macOS: what the system puts into the Window menu of every program.</summary>
internal static class MacWindowMenu
{
    /// <summary>Adds Minimize and Zoom above the items of the program, and Bring All to Front below them.</summary>
    /// <param name="menu">The menu with the items of the program.</param>
    /// <param name="window">The window to minimize and to zoom.</param>
    internal static void Complete(NativeMenu menu, Window window)
    {
        var minimize = Item(UiText.MacMinimize, () => window.WindowState = WindowState.Minimized);
        minimize.Gesture = new KeyGesture(Key.M, KeyModifiers.Meta);
        var zoom = Item(UiText.MacZoom, () =>
            window.WindowState =
                window.WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized
        );
        window.PropertyChanged += (_, change) =>
        {
            if (change.Property == Window.WindowStateProperty)
            {
                // As the system has it.
                minimize.IsEnabled = zoom.IsEnabled = window.WindowState != WindowState.FullScreen;
            }
        };
        menu.Items.Insert(0, minimize);
        menu.Items.Insert(1, zoom);
        menu.Items.Insert(2, new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(Item(UiText.MacAllToFront, () => BringToFront(window)));
    }

    /// <summary>Brings a window and those it owns in front of other programs, in the order they have.</summary>
    private static void BringToFront(Window window)
    {
        Window[] all = [.. Family(window).Where(each => each.WindowState != WindowState.Minimized)];
        Window.SortWindowsByZOrder(all);
        foreach (var each in all)
        {
            each.Activate();
        }
    }

    private static IEnumerable<Window> Family(Window window) =>
        window.OwnedWindows.SelectMany(Family).Prepend(window).Where(each => each.IsVisible);

    private static NativeMenuItem Item(UiText text, Action run)
    {
        var item = new NativeMenuItem(Messages.Get(text));
        item.Click += (_, _) => run();
        return item;
    }
}
