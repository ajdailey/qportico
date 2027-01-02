using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace QPortico.Ui.Platform;

/// <summary>
/// Tells the repeats of a held key from its press, which the toolkit does not. Only the key that went down last
/// repeats. Drops the repeats of a key that has done its work: <see cref="Spend"/> was called, or it closed a dialog or
/// opened a window.
/// </summary>
/// <remarks>
/// A release can go to another program, and macOS tells none while Cmd is down. A press that is taken for a repeat
/// because of that is lost once: its own release is told. The release is also lost while a closed dialog gives the
/// focus back, so after <see cref="Pause"/> without a repeat the next press counts.
/// </remarks>
internal static class HeldKey
{
    /// <summary>Longer than the systems wait before the first repeat.</summary>
    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    private static bool _isRegistered;

    private static PhysicalKey _down;

    /// <summary>When it last went down or repeated.</summary>
    private static long _at;

    /// <summary>The window in which the key went down.</summary>
    private static Window? _window;

    /// <summary>That window's owner, which gets the repeats when a dialog closes with the press.</summary>
    private static WindowBase? _owner;

    /// <summary>Whether the repeats of the key are dropped.</summary>
    private static bool _isSpent;

    /// <summary>Whether the last key that went down was dropped. Some systems tell its text all the same.</summary>
    private static bool _isDropped;

    /// <summary>The window of that key. Another one gets its text, such as that of an input method.</summary>
    private static Window? _last;

    /// <summary>Whether the key that is going down now was down already. Ask only while that event is handled.</summary>
    internal static bool IsRepeat { get; private set; }

    /// <summary>Measures the pause. A test sets its own.</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Starts it for all windows. Call it before all other class handlers for keys.</summary>
    internal static void Register()
    {
        if (_isRegistered)
        {
            return;
        }
        _isRegistered = true;
        Listen<Window>(window => window);
        // The keys of a context menu or a flyout do not pass the window: their popup is in no window, unlike that of a list.
        // At the root, as ModifiedKeys asks right below it.
        Listen<PopupRoot>(
            popup => popup.FindLogicalAncestorOfType<Window>(),
            popup => (popup.Parent as Popup)?.GetVisualParent() is null
        );
        InputElement.TextInputEvent.AddClassHandler<Window>(
            (window, e) => e.Handled |= _isDropped && window == _last,
            RoutingStrategies.Tunnel
        );
        // Back from another program, where the key can have gone up. The owner of a dialog that closes with the press
        // becomes active too, and the key is still down.
        WindowBase.IsActiveProperty.Changed.AddClassHandler<Window>(
            (window, _) =>
            {
                if (window.IsActive && window == _window)
                {
                    Forget();
                }
            }
        );
    }

    /// <summary>
    /// Drops the repeats of the key that is down, in every control, until it goes up or another key goes down. Without
    /// effect when none is.
    /// </summary>
    internal static void Spend() => _isSpent = _down != PhysicalKey.None;

    /// <summary>Keeps the key that is going down now from every control, with its text and its repeats.</summary>
    internal static void Drop(KeyEventArgs e)
    {
        e.Handled = true;
        _isDropped = true;
        Spend();
    }

    private static void Listen<T>(Func<T, Window?> window, Func<T, bool>? isFirst = null)
        where T : InputElement
    {
        InputElement.KeyDownEvent.AddClassHandler<T>(
            (target, e) =>
            {
                if (isFirst?.Invoke(target) != false)
                {
                    Down(window(target), e);
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );
        InputElement.KeyUpEvent.AddClassHandler<T>(
            (_, e) =>
            {
                _isDropped = false;
                if (e.PhysicalKey == _down || e.Key is Key.LWin or Key.RWin)
                {
                    Forget();
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );
    }

    private static void Down(Window? window, KeyEventArgs e)
    {
        _last = window;
        IsRepeat =
            e.PhysicalKey != PhysicalKey.None
            && e.PhysicalKey == _down
            && Clock.GetElapsedTime(_at) < Pause
            && (
                window == _window
                // The dialog has closed with the press, or a window has opened with it.
                || (
                    window is not null
                    && (window == _owner || (_window is not null && window.Owner == _window))
                )
            );
        // In another window the press was for the first one.
        _isDropped = IsRepeat && (_isSpent || window != _window);
        if (_isDropped)
        {
            _at = Clock.GetTimestamp();
            e.Handled = true;
            return;
        }
        // Another modifier key leaves the repeats going, and a key without a place is not one of the keyboard.
        if (
            e.PhysicalKey != PhysicalKey.None
            && e.Key
                is not (
                    Key.LeftShift
                    or Key.RightShift
                    or Key.LeftCtrl
                    or Key.RightCtrl
                    or Key.LeftAlt
                    or Key.RightAlt
                )
        )
        {
            (_down, _window, _owner) = (e.PhysicalKey, window, window?.Owner);
            _at = Clock.GetTimestamp();
            _isSpent &= IsRepeat;
        }
    }

    private static void Forget()
    {
        (_down, _window, _owner, _last) = (PhysicalKey.None, null, null, null);
        _isSpent = _isDropped = false;
    }
}
