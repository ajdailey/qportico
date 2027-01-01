using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Tests;

/// <summary>Records what a terminal passes on.</summary>
internal sealed class RecordingInput : ISessionInput
{
    internal List<string> Calls { get; } = [];

    internal List<TerminalKeyPress> Presses { get; } = [];

    /// <summary>Gets the keys and the text too, or null.</summary>
    internal ITerminalEmulator? Emulator { get; set; }

    internal TerminalSize Size { get; private set; }

    /// <summary>Returns the calls so far and forgets them.</summary>
    internal IReadOnlyList<string> Taken()
    {
        string[] calls = [.. Calls];
        Calls.Clear();
        return calls;
    }

    public void Update() => Calls.Add("update");

    public void Press(TerminalKeyPress key)
    {
        Presses.Add(key);
        Emulator?.Press(key);
        var action = key.Action.ToString().ToLowerInvariant();
        Calls.Add($"{action} {key.Text ?? key.Key.ToString()}");
    }

    public void Type(string text)
    {
        Emulator?.Type(text);
        Calls.Add($"type {text}");
    }

    public void Mouse(TerminalMouse mouse) =>
        Calls.Add($"mouse {mouse.Action} {mouse.Button} {mouse.Column},{mouse.Row}");

    public void Wheel(TerminalMouse mouse, bool scroll) =>
        Calls.Add($"{(scroll ? "scroll" : "wheel")} {mouse.Action} {mouse.Column},{mouse.Row}");

    public void Focus(bool focused) => Calls.Add($"focus {focused}");

    internal CellPixels Cell { get; private set; }

    public void Resize(TerminalSize size, CellPixels cell)
    {
        (Size, Cell) = (size, cell);
        Calls.Add($"resize {size.Columns}x{size.Rows}");
    }

    public void ScrollTo(int offset) => Calls.Add($"scroll to {offset}");

    public void StartSelection(int column, int row, SelectionUnit unit) =>
        Calls.Add($"select {column},{row} {unit}");

    public void ExtendSelection(int column, int row, int scrollRows) =>
        Calls.Add($"extend {column},{row} {scrollRows}");

    public void EndSelection() => Calls.Add("selected");

    public void MiddleClick() => Calls.Add("middle click");

    public void ClearSelection() => Calls.Add("clear");

    public void SeeQuestion(bool isSeen) => Calls.Add($"see {isSeen}");

    public void Zoom(int steps) => Calls.Add($"zoom {steps}");

    public void PictureChanged() => Calls.Add("picture changed");

    public void Choose(MessageAction action) => Calls.Add($"choose {action}");
}
