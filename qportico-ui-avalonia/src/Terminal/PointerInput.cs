using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QPortico.App.Log;
using QPortico.App.View;
using QPortico.Core.Terminal;
using MouseButton = QPortico.Core.Terminal.MouseButton;

namespace QPortico.Ui.Terminal;

/// <summary>
/// The mouse over a terminal. The program gets it when it asked for it, else it selects and
/// scrolls; Shift always selects and scrolls. For the UI thread.
/// </summary>
/// <param name="owner">The terminal.</param>
/// <param name="input">The session.</param>
/// <param name="keys">Knows the modifier that zooms.</param>
/// <param name="activity">The trail of UI operations.</param>
internal sealed class PointerInput(
    TerminalControl owner,
    ISessionInput input,
    KeyMapper keys,
    UiActivity activity
)
{
    /// <summary>The time between two scrolls while a drag is past the edge.</summary>
    internal static readonly TimeSpan EdgeInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>The most wheel steps taken from one event.</summary>
    private const int _mostSteps = 10;

    /// <summary>The button the program saw go down.</summary>
    private MouseButton _sent;
    private (int Column, int Row) _cell;
    private (int Column, int Row)? _anchor;
    private bool _selecting;
    private Point _pointer;
    private TimeSpan _scrolled;
    private bool _edgeAsked;
    private double _wheel;

    /// <summary>A button went down.</summary>
    internal void Pressed(PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(owner);
        var button = point.Properties.PointerUpdateKind switch
        {
            PointerUpdateKind.LeftButtonPressed => MouseButton.Left,
            PointerUpdateKind.MiddleButtonPressed => MouseButton.Middle,
            PointerUpdateKind.RightButtonPressed => MouseButton.Right,
            _ => MouseButton.None,
        };
        _pointer = point.Position;
        _cell = owner.CellAt(_pointer);
        if (button == MouseButton.None)
        {
            return;
        }
        if (IsForProgram(e.KeyModifiers))
        {
            _sent = button;
            Send(MouseAction.Press, button, e.KeyModifiers);
            e.Handled = true;
        }
        else if (button == MouseButton.Left)
        {
            Select(e);
            e.Handled = true;
        }
        else if (button == MouseButton.Middle)
        {
            input.MiddleClick();
            e.Handled = true;
        }
    }

    /// <summary>The pointer moved.</summary>
    internal void Moved(PointerEventArgs e)
    {
        _pointer = e.GetPosition(owner);
        var cell = owner.CellAt(_pointer);
        if (_selecting || _anchor is not null)
        {
            Extend(cell);
            return;
        }
        if (cell == _cell)
        {
            return;
        }
        _cell = cell;
        if (_sent != MouseButton.None || IsForProgram(e.KeyModifiers))
        {
            Send(MouseAction.Move, _sent, e.KeyModifiers);
        }
    }

    /// <summary>A button went up.</summary>
    internal void Released(PointerReleasedEventArgs e)
    {
        if (_sent != MouseButton.None)
        {
            _cell = owner.CellAt(e.GetPosition(owner));
            Send(MouseAction.Release, _sent, e.KeyModifiers);
            // Else a right button would open the menu as well.
            e.Handled = true;
        }
        else if (_selecting && e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left)
        {
            input.EndSelection();
        }
        Stop();
    }

    /// <summary>Another control took the pointer.</summary>
    internal void Stop()
    {
        _sent = MouseButton.None;
        _selecting = false;
        _anchor = null;
    }

    /// <summary>The wheel turned. Parts of a step, as from a touchpad, add up.</summary>
    internal void Wheel(PointerWheelEventArgs e)
    {
        e.Handled = true;
        // Shift turns the wheel sideways on some systems.
        var delta = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        _wheel = Math.Sign(delta) == -Math.Sign(_wheel) ? delta : _wheel + delta;
        var steps = (int)_wheel;
        _wheel -= steps;
        if (steps == 0)
        {
            return;
        }
        if (e.KeyModifiers.HasFlag(keys.Command))
        {
            input.Zoom(steps);
            return;
        }
        var (column, row) = owner.CellAt(e.GetPosition(owner));
        var mouse = new TerminalMouse(
            steps > 0 ? MouseAction.WheelUp : MouseAction.WheelDown,
            MouseButton.None,
            column,
            row,
            KeyMapper.Modifiers(e.KeyModifiers)
        );
        for (var i = 0; i < Math.Min(Math.Abs(steps), _mostSteps); i++)
        {
            input.Wheel(mouse, scroll: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
    }

    private bool HasMouse => owner.Frame?.Modes.HasFlag(TerminalModes.Mouse) == true;

    private bool IsForProgram(KeyModifiers held) => HasMouse && !held.HasFlag(KeyModifiers.Shift);

    private void Send(MouseAction action, MouseButton button, KeyModifiers held) =>
        input.Mouse(
            new TerminalMouse(action, button, _cell.Column, _cell.Row, KeyMapper.Modifiers(held))
        );

    /// <summary>
    /// Starts a selection: by words for a double click, by lines for a triple one. A single click
    /// clears it, and only a drag starts a new one.
    /// </summary>
    private void Select(PointerPressedEventArgs e)
    {
        var selected = owner.Frame?.HasSelection == true;
        var clicks = ((e.ClickCount - 1) % 3) + 1;
        if (clicks == 1 && selected && !HasMouse && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _selecting = true;
            input.ExtendSelection(_cell.Column, _cell.Row, 0);
        }
        else if (clicks == 1)
        {
            if (selected)
            {
                input.ClearSelection();
            }
            _anchor = _cell;
        }
        else
        {
            _anchor = null;
            _selecting = true;
            input.StartSelection(
                _cell.Column,
                _cell.Row,
                clicks == 2 ? SelectionUnit.Word : SelectionUnit.Line
            );
        }
    }

    private void Extend((int Column, int Row) cell)
    {
        if (cell != _cell)
        {
            _cell = cell;
            if (_anchor is { } anchor)
            {
                _anchor = null;
                _selecting = true;
                input.StartSelection(anchor.Column, anchor.Row, SelectionUnit.Character);
            }
            input.ExtendSelection(cell.Column, cell.Row, 0);
        }
        AskForEdge();
    }

    /// <summary>Goes on scrolling before each paint while a drag is above or below the rows.</summary>
    private void AskForEdge()
    {
        if (
            !_edgeAsked
            && _selecting
            && owner.RowsPastEdge(_pointer) != 0
            && TopLevel.GetTopLevel(owner) is { } window
        )
        {
            _edgeAsked = true;
            window.RequestAnimationFrame(now =>
                activity.Run("scroll-at-edge", () => ScrollAtEdge(now))
            );
        }
    }

    private void ScrollAtEdge(TimeSpan now)
    {
        _edgeAsked = false;
        var rows = owner.RowsPastEdge(_pointer);
        if (!_selecting || rows == 0)
        {
            return;
        }
        if ((now - _scrolled).Duration() >= EdgeInterval)
        {
            _scrolled = now;
            input.ExtendSelection(_cell.Column, _cell.Row, rows);
        }
        AskForEdge();
    }
}
