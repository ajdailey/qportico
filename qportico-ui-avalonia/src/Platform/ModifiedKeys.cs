using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using QPortico.Ui.Secrets;

namespace QPortico.Ui.Platform;

/// <summary>
/// Keeps Space and Enter with Alt, Ctrl or Cmd from the controls of every window. The toolkit presses a button, a check
/// box and a list with them as it does without, so Alt+Space could answer a question with the button that has the focus.
/// </summary>
/// <remarks>
/// Windows opens the window's menu only for a key that nothing has handled. So Alt+Space is marked as handled on its way
/// to the control, and the mark is taken back at the window, which comes last.
/// </remarks>
internal static class ModifiedKeys
{
    /// <summary>A control that gets these keys too, as it has a meaning of its own for them. Set its default value.</summary>
    internal static readonly AttachedProperty<bool> TakesAllProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("TakesAll", typeof(ModifiedKeys));

    private static bool _isRegistered;

    /// <summary>The key that is on its way and that opens the window's menu.</summary>
    private static KeyEventArgs? _opensMenu;

    /// <summary>Starts it for all windows. A second call has no effect.</summary>
    internal static void Register()
    {
        if (_isRegistered)
        {
            return;
        }
        _isRegistered = true;
        HeldKey.Register();
        InputElement.KeyDownEvent.AddClassHandler<Window>(
            (_, e) => Down(e),
            RoutingStrategies.Tunnel
        );
        InputElement.KeyDownEvent.AddClassHandler<Window>(
            (_, e) => Arrive(e),
            RoutingStrategies.Bubble,
            handledEventsToo: true
        );
    }

    private static void Down(KeyEventArgs e)
    {
        _opensMenu = null;
        if (!IsForNothing(e))
        {
            return;
        }
        e.Handled = true;
        if (OpensMenu(e))
        {
            // Not spent: the menu takes the release, so the next press would count as a repeat.
            _opensMenu = e;
            return;
        }
        // The modifier can go up first. The repeats would then press the control.
        HeldKey.Spend();
    }

    private static void Arrive(KeyEventArgs e)
    {
        if (e == _opensMenu)
        {
            _opensMenu = null;
            e.Handled = false;
        }
    }

    /// <summary>A text field gets the space, which AltGr types on some layouts.</summary>
    private static bool IsForNothing(KeyEventArgs e) =>
        (e.KeyModifiers & ~KeyModifiers.Shift) != 0
        && !(e.Source is Control control && control.GetValue(TakesAllProperty))
        && (e.Key == Key.Enter || (e.Key == Key.Space && e.Source is not (TextBox or SecretField)));

    private static bool OpensMenu(KeyEventArgs e) =>
        e.PlatformKeyInfo?.Format == KnownPlatformKeyInfoFormats.Win32
        && e.Key == Key.Space
        && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
        && !e.KeyModifiers.HasFlag(KeyModifiers.Control);
}
