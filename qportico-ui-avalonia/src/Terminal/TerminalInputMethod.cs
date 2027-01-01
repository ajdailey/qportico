using Avalonia;
using Avalonia.Input.TextInput;

namespace QPortico.Ui.Terminal;

/// <summary>Shows an input method where the cursor is and what text it composes.</summary>
/// <param name="owner">The terminal.</param>
internal sealed class TerminalInputMethod(TerminalControl owner) : TextInputMethodClient
{
    /// <inheritdoc/>
    public override Visual TextViewVisual => owner;

    /// <inheritdoc/>
    public override bool SupportsPreedit => true;

    /// <summary>False: the screen belongs to the program, and it can hold secrets.</summary>
    public override bool SupportsSurroundingText => false;

    /// <inheritdoc/>
    public override string SurroundingText => "";

    /// <inheritdoc/>
    public override Rect CursorRectangle => owner.CursorBounds;

    /// <inheritdoc/>
    public override TextSelection Selection
    {
        get => default;
        set { }
    }

    /// <inheritdoc/>
    public override void SetPreeditText(string? preeditText) => owner.ShowPreedit(preeditText);

    /// <summary>Tells the input method that the cursor moved.</summary>
    internal void CursorMoved() => RaiseCursorRectangleChanged();
}
