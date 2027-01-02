using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using QPortico.Ui.Secrets;

namespace QPortico.Ui.Platform;

/// <summary>
/// Keeps Space and Enter with Alt, Ctrl or Cmd from the controls of every window. The toolkit presses a button, a check
/// box and a list with them as it does without, so Alt+Space could answer a question with the button that has the focus.
/// </summary>
/// <remarks>
/// The key is marked as handled below the window, not at it: the toolkit's access keys listen there, and would take
/// the release of Alt for a tap, which opens the menu bar. Windows opens the window's menu only for a key that nothing
/// has handled, so for Alt+Space the mark is taken back at the window, which comes last. Space can go on repeating after
/// Alt is up, and would then press the control.
/// </remarks>
internal static class ModifiedKeys
{
    /// <summary>A control that gets these keys too, as it has a meaning of its own for them.</summary>
    internal static readonly AttachedProperty<bool> TakesAllProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("TakesAll", typeof(ModifiedKeys));

    private static bool _isRegistered;

    /// <summary>The key that is kept from the controls, and the window where its way ends.</summary>
    private static (KeyEventArgs Key, TopLevel Root)? _way;

    /// <summary>Whether the key that is down was Alt+Space.</summary>
    private static bool _openedMenu;

    /// <summary>Starts it for all windows. A second call has no effect.</summary>
    internal static void Register()
    {
        if (_isRegistered)
        {
            return;
        }
        _isRegistered = true;
        HeldKey.Register();
        // A flyout is a window of its own, whose keys do not pass the one below.
        InputElement.KeyDownEvent.AddClassHandler<InputElement>(
            (element, e) =>
            {
                if (element.GetVisualParent() is TopLevel root)
                {
                    Down(root, e);
                }
            },
            RoutingStrategies.Tunnel
        );
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>(
            Arrive,
            RoutingStrategies.Bubble,
            handledEventsToo: true
        );
    }

    private static void Down(TopLevel root, KeyEventArgs e)
    {
        _openedMenu &= HeldKey.IsRepeat;
        if (IsForNothing(e))
        {
            e.Handled = true;
            _way = (e, root);
        }
        else if (_openedMenu && e.Key == Key.Space && !OpensMenu(e))
        {
            HeldKey.Drop(e);
        }
    }

    private static void Arrive(TopLevel root, KeyEventArgs e)
    {
        // Nothing has the focus. The default button listens at the window.
        var isAtWindow = !e.Handled && e.Source == root && IsForNothing(e);
        var isKept = isAtWindow || _way == (e, root);
        // A text field and the terminal let Alt+Space through, and would get the repeats as text.
        if (OpensMenu(e) && (isKept || !e.Handled))
        {
            // Not dropped: the menu takes the release, so the next Alt+Space would count as a repeat.
            (_way, _openedMenu, e.Handled) = (null, true, false);
            return;
        }
        if (!isKept)
        {
            return;
        }
        (_way, _openedMenu) = (null, false);
        // The modifier can go up first. The repeats would then press the control.
        HeldKey.Drop(e);
    }

    /// <summary>A text field gets the space, which AltGr types on some layouts.</summary>
    private static bool IsForNothing(KeyEventArgs e) =>
        (e.KeyModifiers & ~KeyModifiers.Shift) != 0
        && !(e.Source is Control control && control.GetValue(TakesAllProperty))
        && (e.Key == Key.Enter || (e.Key == Key.Space && e.Source is not (TextBox or SecretField)));

    /// <summary>An open menu keeps the key.</summary>
    private static bool OpensMenu(KeyEventArgs e) =>
        e.PlatformKeyInfo?.Format == KnownPlatformKeyInfoFormats.Win32
        && e.Key == Key.Space
        && e.KeyModifiers.HasFlag(KeyModifiers.Alt)
        && !e.KeyModifiers.HasFlag(KeyModifiers.Control)
        && (e.Source as ILogical)?.FindLogicalAncestorOfType<MenuBase>(includeSelf: true) is null;
}
