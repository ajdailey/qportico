using Avalonia.Controls;
using QPortico.App.I18n;
using QPortico.Core.Util;

namespace QPortico.Ui.Dialogs;

/// <summary>
/// The list of fonts in the Preferences dialog: the default one, and the fixed-width ones once they are known. The font
/// of the settings is always in it.
/// </summary>
internal sealed class FontBoxList
{
    private readonly ComboBox _box;
    private readonly string? _current;
    private readonly bool _isRefused;

    /// <summary>The names in the order of the list; null for the default font.</summary>
    private IReadOnlyList<string?> _families = [];

    private IReadOnlyList<string>? _waiting;
    private bool _isListed;

    /// <summary>Fills the list with what is known at once.</summary>
    /// <param name="box">The list.</param>
    /// <param name="current">The font of the settings, or null.</param>
    /// <param name="isRefused">True when it cannot be used.</param>
    internal FontBoxList(ComboBox box, string? current, bool isRefused)
    {
        _box = box;
        _current = current;
        _isRefused = isRefused;
        Fill(current is null ? [null] : [null, current], current, WaitingLine());
        box.DropDownClosed += (_, _) =>
        {
            if (_waiting is { } families)
            {
                _waiting = null;
                Take(families);
            }
        };
    }

    /// <summary>The selected font, or null for the default one.</summary>
    internal string? Chosen => _families[Math.Max(0, _box.SelectedIndex)];

    /// <summary>Takes the fixed-width fonts. An open list keeps its entries until it closes.</summary>
    /// <param name="families">The names, in their order.</param>
    internal void Show(IReadOnlyList<string> families)
    {
        if (_box.IsDropDownOpen)
        {
            _waiting = families;
            return;
        }
        Take(families);
    }

    /// <summary>Tells that the other fonts follow. It cannot be selected.</summary>
    private static ComboBoxItem WaitingLine() =>
        new() { Content = Messages.Get(UiText.PreferencesFontsWait), IsEnabled = false };

    private void Take(IReadOnlyList<string> families)
    {
        var all = new List<string?> { null };
        var same = families.FirstOrDefault(each =>
            string.Equals(each, _current, StringComparison.OrdinalIgnoreCase)
        );
        _isListed = same is not null;
        if (_current is not null && !_isListed)
        {
            all.Add(_current);
        }
        // The spelling of the settings stays, or OK would change them.
        all.AddRange(families.Select(each => each == same ? _current : each));
        Fill(all, Chosen);
    }

    private void Fill(IReadOnlyList<string?> families, string? chosen, params ComboBoxItem[] more)
    {
        _families = families;
        _box.ItemsSource = (object[])[.. families.Select(Label), .. more];
        _box.SelectedIndex = families.ToList().IndexOf(chosen);
    }

    /// <summary>The name of a font is text of whoever made it.</summary>
    private string Label(string? family) =>
        family is null ? Messages.Get(UiText.PreferencesFontDefault)
        : _isRefused && !_isListed && family == _current
            ? Messages.Format(UiText.PreferencesFontRefused, HostText.Reveal(family))
        : HostText.Reveal(family);
}
