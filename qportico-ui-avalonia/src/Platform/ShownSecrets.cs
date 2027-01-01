using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using QPortico.Ui.Secrets;

namespace QPortico.Ui.Platform;

/// <summary>Knows the fields of each window that show their text, also those in a tab that is not selected.</summary>
internal static class ShownSecrets
{
    private static readonly Dictionary<SecretField, Window> _fields = [];

    static ShownSecrets()
    {
        SecretField.IsShownProperty.Changed.AddClassHandler<SecretField>(
            (field, _) => Follow(field)
        );
        Window.WindowClosedEvent.AddClassHandler<Window>(
            (window, _) =>
            {
                foreach (var field in Of(window))
                {
                    _fields.Remove(field);
                }
            }
        );
    }

    /// <summary>
    /// Raised with a window when a field in it starts or stops to show its text, before that is drawn.
    /// </summary>
    internal static event Action<Window>? Changed;

    /// <summary>Whether a field of a window shows its text.</summary>
    /// <param name="window">The window.</param>
    internal static bool Has(Window window) => _fields.ContainsValue(window);

    /// <summary>Hides the text in every field of a window. What was typed stays.</summary>
    /// <param name="window">The window.</param>
    internal static void Hide(Window window)
    {
        foreach (var field in Of(window))
        {
            field.SetCurrentValue(SecretField.IsShownProperty, false);
        }
    }

    private static List<SecretField> Of(Window window) =>
        [.. _fields.Where(each => each.Value == window).Select(each => each.Key)];

    private static void Follow(SecretField field)
    {
        _fields.Remove(field, out var before);
        var now = field.IsShown ? WindowOf(field) : null;
        if (now is not null)
        {
            _fields.Add(field, now);
        }
        else if (field.IsShown)
        {
            // It hides its text itself when it leaves a window.
            field.AttachedToVisualTree += Attached;
        }
        if ((now ?? before) is { } window)
        {
            Changed?.Invoke(window);
        }
    }

    private static void Attached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var field = (SecretField)sender!;
        field.AttachedToVisualTree -= Attached;
        Follow(field);
    }

    private static Window? WindowOf(SecretField field)
    {
        var top = TopLevel.GetTopLevel(field);
        while (top is PopupRoot popup)
        {
            top = popup.ParentTopLevel;
        }
        return top as Window;
    }
}
