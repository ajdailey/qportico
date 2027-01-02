using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace QPortico.Ui.Platform;

/// <summary>What the toolkit tells a screen reader of the controls in a window.</summary>
internal static class PeerTree
{
    /// <summary>
    /// Connects a control that shows again. The toolkit takes the parent from what a screen reader saw hidden, and gives
    /// it back only when someone asks for the parts of the parent. Until then a focused field in the control has no
    /// window, and Windows names nothing.
    /// </summary>
    /// <param name="control">The control, which is visible now.</param>
    internal static void Connect(Control control)
    {
        if (control.GetVisualParent() is Control parent)
        {
            // None when no screen reader has asked.
            ControlAutomationPeer.FromElement(parent)?.GetChildren();
        }
    }
}
