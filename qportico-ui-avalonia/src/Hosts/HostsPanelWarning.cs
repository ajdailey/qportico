using Avalonia.Automation;
using Avalonia.Controls;
using QPortico.App.I18n;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Hosts;

/// <summary>The warning above the hosts, with the button that hides it.</summary>
internal sealed class HostsPanelWarning
{
    private readonly LiveArea _area;
    private readonly TextBlock _text;
    private readonly Button _button;
    private readonly TextBox _search;

    /// <summary>Takes the controls of the panel.</summary>
    /// <param name="area">Holds the others.</param>
    /// <param name="text">Shows the warning.</param>
    /// <param name="button">Hides it.</param>
    /// <param name="search">Gets the focus of a button that goes.</param>
    /// <param name="isChecked">Called when the user presses the button.</param>
    internal HostsPanelWarning(
        LiveArea area,
        TextBlock text,
        Button button,
        TextBox search,
        Action isChecked
    )
    {
        _area = area;
        _text = text;
        _button = button;
        _search = search;
        var label = Messages.Get(UiText.ButtonHostsChecked);
        // A narrow panel has no room for it in one line.
        button.Content = new TextBlock
        {
            Text = label,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        AutomationProperties.SetName(button, label);
        button.Click += (_, _) => isChecked();
    }

    /// <summary>Shows a warning, or nothing for null.</summary>
    internal void Show(string? warning)
    {
        if (warning is null && _button.IsKeyboardFocusWithin)
        {
            _search.Focus();
        }
        _button.IsVisible = warning is not null;
        _area.Show(_text, warning);
    }
}
