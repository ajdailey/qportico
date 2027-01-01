using Avalonia.Input;
using Avalonia.Interactivity;

namespace QPortico.Ui.Tests.Platform;

/// <summary>A key as Windows tells it. The headless platform gives no information of a platform.</summary>
internal static class WindowsKey
{
    /// <summary>Sends the press of Space or Enter to a control.</summary>
    /// <returns>The event. Windows opens the window's menu when it is Alt+Space and not handled.</returns>
    internal static KeyEventArgs Press(Interactive target, PhysicalKey place, KeyModifiers held)
    {
        var e = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = place == PhysicalKey.Space ? Key.Space : Key.Enter,
            PhysicalKey = place,
            KeyModifiers = held,
            PlatformKeyInfo = new PlatformKeyInfo(KnownPlatformKeyInfoFormats.Win32),
        };
        target.RaiseEvent(e);
        return e;
    }
}
