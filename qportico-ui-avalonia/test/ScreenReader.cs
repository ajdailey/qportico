using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace QPortico.Ui.Tests;

/// <summary>
/// Gets what a screen reader gets on Windows: changes of the controls it has read before, and only of those it can
/// still find in the window.
/// </summary>
internal sealed class ScreenReader
{
    private readonly AutomationPeer _window;
    private readonly HashSet<AutomationPeer> _known = [];

    /// <summary>Reads a window.</summary>
    internal ScreenReader(Window window)
    {
        _window = ControlAutomationPeer.CreatePeerForElement(window);
        Read();
    }

    /// <summary>The texts it said without being asked.</summary>
    internal List<string> Said { get; } = [];

    /// <summary>Reads the window again.</summary>
    internal void Read() => Read(_window);

    /// <summary>Returns whether the way up from a control ends at the window.</summary>
    internal bool Finds(Control control) =>
        Finds(ControlAutomationPeer.CreatePeerForElement(control));

    private bool Finds(AutomationPeer peer)
    {
        while (peer.GetParent() is { } parent)
        {
            peer = parent;
        }
        return peer == _window;
    }

    private void Read(AutomationPeer peer)
    {
        if (_known.Add(peer))
        {
            peer.PropertyChanged += (_, e) =>
            {
                if (
                    e.Property == AutomationElementIdentifiers.NameProperty
                    && peer.GetLiveSetting() != AutomationLiveSetting.Off
                    && e.NewValue is string { Length: > 0 } text
                    && Finds(peer)
                    && !peer.IsOffscreen()
                )
                {
                    Said.Add(text);
                }
            };
        }
        foreach (var child in peer.GetChildren())
        {
            Read(child);
        }
    }
}
