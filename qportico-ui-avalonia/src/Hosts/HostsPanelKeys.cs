using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using QPortico.App.View;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Hosts;

/// <summary>The keys of the panel with the hosts, in its search field and in its list.</summary>
internal sealed class HostsPanelKeys
{
    private readonly HostsPanel _panel;
    private readonly TextBox _search;

    /// <summary>Takes the keys from now on.</summary>
    internal HostsPanelKeys(HostsPanel panel, ListBox list, TextBox search)
    {
        _panel = panel;
        _search = search;
        // Before the list, which would type into nothing and move on a held key.
        list.AddHandler(InputElement.KeyDownEvent, ListKeyDown, RoutingStrategies.Tunnel);
        list.AddHandler(InputElement.TextInputEvent, ListTextInput, RoutingStrategies.Tunnel);
        search.AddHandler(InputElement.KeyDownEvent, SearchKeyDown, RoutingStrategies.Tunnel);
    }

    private void SearchKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up when e.KeyModifiers == KeyModifiers.None:
                e.Handled = true;
                _panel.EnterList();
                break;
            case Key.Enter:
                e.Handled = true;
                // Without a search the first host is no hit, and Enter would connect to a host nobody chose.
                if (
                    !HeldKey.IsRepeat
                    && !string.IsNullOrWhiteSpace(_search.Text)
                    && _panel.FirstHost is { } hit
                )
                {
                    _panel.Choose(hit, HostAction.Connect);
                }
                break;
            case Key.Escape:
                e.Handled = true;
                if (HeldKey.IsRepeat)
                {
                    break;
                }
                if (string.IsNullOrEmpty(_search.Text))
                {
                    HeldKey.Spend();
                    _panel.Leave();
                }
                else
                {
                    _search.Clear();
                }
                break;
        }
    }

    private void ListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_panel.Item is not { } item)
        {
            return;
        }
        if (e is { Key: Key.F10, KeyModifiers: KeyModifiers.Shift } && !HeldKey.IsRepeat)
        {
            // The toolkit has this key on Windows only, and there not when Shift goes up first.
            e.Handled = true;
            _panel.Menus.Open(item.Key, _panel.RowOrList(item), atPointer: false);
        }
        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        var isGroup = item.Kind == HostItemKind.Group;
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                if (HeldKey.IsRepeat)
                {
                    break;
                }
                if (isGroup)
                {
                    _panel.Toggle(item, !item.IsOpen);
                }
                else if (item.Kind == HostItemKind.Host)
                {
                    _panel.Choose(item, HostAction.Connect);
                }
                break;
            case Key.Left or Key.Right:
                e.Handled = true;
                if (isGroup && item.IsOpen != (e.Key == Key.Right))
                {
                    _panel.Toggle(item, e.Key == Key.Right);
                }
                else if (!isGroup && e.Key == Key.Left)
                {
                    _panel.SelectGroup();
                }
                break;
            case Key.Escape:
                e.Handled = true;
                _search.Focus();
                break;
            case Key.F2 when !HeldKey.IsRepeat:
                e.Handled = true;
                _panel.Choose(item, HostAction.Edit);
                break;
            case Key.Delete when !HeldKey.IsRepeat:
                e.Handled = true;
                _panel.Choose(item, HostAction.Delete);
                break;
        }
    }

    /// <summary>Letters typed in the list go on with the search.</summary>
    private void ListTextInput(object? sender, TextInputEventArgs e)
    {
        e.Handled = true;
        if (string.IsNullOrWhiteSpace(e.Text) || e.Text.Any(char.IsControl))
        {
            return;
        }
        _search.Text += e.Text;
        _search.Focus();
        _search.CaretIndex = _search.Text!.Length;
    }
}
