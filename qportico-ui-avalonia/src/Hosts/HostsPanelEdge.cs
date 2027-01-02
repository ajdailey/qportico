using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using QPortico.App.I18n;

namespace QPortico.Ui.Hosts;

/// <summary>Changes the width of the panel at its edge, with the mouse or with the arrow keys.</summary>
internal sealed class HostsPanelEdge
{
    /// <summary>What one press of a key adds or takes.</summary>
    internal const int Step = 10;

    private readonly HostsPanel _panel;
    private readonly Action _done;

    /// <summary>A key has changed the width, and is not up yet.</summary>
    private bool _isMoving;

    /// <summary>Takes the mouse and the keys from now on.</summary>
    /// <param name="panel">The panel.</param>
    /// <param name="edge">The control at its edge.</param>
    /// <param name="done">Called once at the end of a change, which saves the width.</param>
    internal HostsPanelEdge(HostsPanel panel, Thumb edge, Action done)
    {
        _panel = panel;
        _done = done;
        AutomationProperties.SetName(edge, Messages.Get(UiText.HostsWidth));
        AutomationProperties.SetHelpText(edge, Messages.Get(UiText.HostsWidthHelp));
        edge.DragDelta += (_, e) => Move(e.Vector.X);
        edge.DragCompleted += (_, _) => _done();
        // A click is for the mouse alone: the keys stay with the terminal.
        edge.GettingFocus += (_, e) =>
        {
            if (e.NavigationMethod == NavigationMethod.Pointer)
            {
                e.TryCancel();
            }
        };
        edge.KeyDown += KeyDown;
        edge.KeyUp += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                End();
            }
        };
        edge.LostFocus += (_, _) => End();
    }

    private void KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Left or Key.Right:
                e.Handled = true;
                _isMoving |= Move(e.Key == Key.Left ? -Step : Step);
                break;
            case Key.Escape:
                e.Handled = true;
                _panel.FocusSearch();
                break;
        }
    }

    /// <returns>False at a limit.</returns>
    private bool Move(double by)
    {
        var before = _panel.Bounds.Width;
        var width = (int)Math.Min(before + by, _panel.MaxWidth);
        // A small window shows less than the chosen width. At its limit that width stays.
        if (Math.Abs(width - before) < 1)
        {
            return false;
        }
        _panel.SetWidth(width);
        _panel.UpdateLayout();
        return _panel.Bounds.Width != before;
    }

    private void End()
    {
        if (_isMoving)
        {
            _isMoving = false;
            _done();
        }
    }
}
