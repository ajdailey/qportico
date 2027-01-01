using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QPortico.App.I18n;

namespace QPortico.Ui.Platform;

/// <summary>
/// macOS: the menu with the program's name. The toolkit reads it once, after the application is
/// initialized and before the first window is composed, and adds Services, Hide and Quit. A menu set
/// later is not read; its own "About Avalonia" would stay. Changes to the menu it read do show.
/// </summary>
internal static class MacApplicationMenu
{
    private static readonly KeyGesture _quit = new(Key.Q, KeyModifiers.Meta);

    /// <summary>Gives the application its menu. Call while it is initialized.</summary>
    /// <param name="application">The application.</param>
    internal static void Create(Application application) =>
        NativeMenu.SetMenu(application, new NativeMenu());

    /// <summary>Gives the toolkit's item Quit the program's name, as the toolkit does with Hide.</summary>
    /// <param name="application">The application, once the toolkit has read the menu.</param>
    internal static void NameQuit(Application application)
    {
        var quit = NativeMenu
            .GetMenu(application)
            ?.Items.OfType<NativeMenuItem>()
            .FirstOrDefault(item => _quit.Equals(item.Gesture));
        if (quit is not null)
        {
            quit.Header = Messages.Get(UiText.MacQuit);
        }
    }

    /// <summary>Puts About first. That of a later window takes its place.</summary>
    /// <param name="application">The application.</param>
    /// <param name="about">The item.</param>
    internal static void SetAbout(Application application, NativeMenuItem about)
    {
        if (NativeMenu.GetMenu(application) is not { } menu)
        {
            menu = new NativeMenu();
            NativeMenu.SetMenu(application, menu);
        }
        if (menu.Items is [NativeMenuItem first, ..] && first.Header == about.Header)
        {
            menu.Items.RemoveAt(0);
        }
        menu.Items.Insert(0, about);
    }
}
