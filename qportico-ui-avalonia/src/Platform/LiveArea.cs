using Avalonia;
using Avalonia.Controls;

namespace QPortico.Ui.Platform;

/// <summary>
/// Holds a text that comes and goes and that a screen reader says by itself. Give the text an
/// <c>AutomationProperties.LiveSetting</c>, and never hide it or what is around it in here: close the area instead.
/// </summary>
/// <remarks>
/// On Windows the toolkit tells of a new text only when a screen reader has seen its control before, and it leaves out
/// what is hidden. A closed area takes no room, no focus and no click, and its controls stay known.
/// </remarks>
internal sealed class LiveArea : Decorator
{
    /// <summary>Creates a closed area.</summary>
    public LiveArea() => IsOpen = false;

    /// <summary>Whether the content shows. Open it before the text changes.</summary>
    internal bool IsOpen
    {
        get;
        set
        {
            field = value;
            IsEnabled = value;
            ClipToBounds = !value;
            InvalidateMeasure();
        }
    }

    /// <summary>Shows a text and opens the area, or closes it for a text that is null or empty.</summary>
    /// <param name="text">A control in the area.</param>
    /// <param name="value">Its new text.</param>
    internal void Show(TextBlock text, string? value)
    {
        IsOpen = !string.IsNullOrEmpty(value);
        text.Text = value;
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (IsOpen)
        {
            return base.MeasureOverride(availableSize);
        }
        Child?.Measure(default);
        return default;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (IsOpen)
        {
            return base.ArrangeOverride(finalSize);
        }
        Child?.Arrange(default);
        return finalSize;
    }
}
