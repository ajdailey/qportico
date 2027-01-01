using Avalonia.Controls;
using QPortico.App.Command;
using QPortico.Core.Util.Os;

namespace QPortico.Ui.Platform;

/// <summary>
/// Shows <see cref="MenuTable"/> where the platform has its menus: in the window, or in the macOS
/// menu bar and application menu.
/// </summary>
internal abstract class MenuBar
{
    /// <summary>Creates the menu bar for a platform.</summary>
    /// <param name="os">The platform's values.</param>
    internal static MenuBar Create(OsTraits os) =>
        os.HasApplicationMenu ? new MacMenuBar() : new WindowMenuBar();

    /// <summary>Raised before the user can choose an item.</summary>
    internal abstract event Action? Opened;

    /// <summary>Raised when the menus have closed and the focus can go back.</summary>
    internal abstract event Action? Closed;

    /// <summary>Builds the menus. Call once.</summary>
    /// <param name="window">The main window.</param>
    /// <param name="host">The place for a menu inside the window.</param>
    /// <param name="keymap">The shortcuts to show.</param>
    /// <param name="choose">Called when the user chooses an item.</param>
    internal abstract void Attach(
        Window window,
        Decorator host,
        Keymap keymap,
        Action<CommandId> choose
    );

    /// <summary>Sets or clears an item's mark.</summary>
    /// <param name="command">The item's command.</param>
    /// <param name="marked">True to set it.</param>
    internal abstract void SetMark(CommandId command, bool marked);

    /// <summary>Enables or disables an item.</summary>
    /// <param name="command">The item's command.</param>
    /// <param name="enabled">True to enable it.</param>
    internal abstract void SetEnabled(CommandId command, bool enabled);

    /// <summary>Reports whether an item is enabled.</summary>
    /// <param name="command">The item's command.</param>
    internal abstract bool IsEnabled(CommandId command);

    /// <summary>
    /// Moves the focus to the menu bar and marks its letters; does nothing where the system owns the
    /// menu bar.
    /// </summary>
    internal abstract void Open();
}
