using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.VisualTree;
using QPortico.App.Config;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Hosts;

/// <summary>The panel with the hosts: a search field above one list with the groups and their hosts.</summary>
internal sealed partial class HostsPanel : UserControl, IHostsView
{
    private static readonly HostPanelContent _nothing = new([], null, []);

    private readonly HostsPanelWarning _warning;
    private HostPanelContent _content = _nothing;
    private int _width = HostPanelSettings.UsualWidth;
    private string? _selected;

    /// <summary>Whether the rows are being replaced, which selects nothing.</summary>
    private bool _isFilling;

    /// <summary>Creates the panel without a row.</summary>
    public HostsPanel()
    {
        InitializeComponent();
        Menus = new HostsPanelMenu(this, Act);
        var search = Messages.Get(UiText.HostsSearch);
        SearchBox.PlaceholderText = search;
        AutomationProperties.SetName(SearchBox, search);
        AutomationProperties.SetName(List, Messages.Get(UiText.HostsList));
        AutomationProperties.SetName(AddButton, Messages.Get(UiText.HostsAdd));
        ToolTip.SetTip(AddButton, Messages.Get(UiText.HostsAdd));
        List.ItemTemplate = new FuncDataTemplate<HostItem>(
            (item, _) => item is null ? null : new HostRowView(item)
        );
        List.ContainerPrepared += (_, e) =>
            AutomationProperties.SetName(
                e.Container,
                e.Index < _content.Items.Count ? _content.Items[e.Index].Spoken : null
            );
        List.SelectionChanged += (_, _) =>
        {
            if (!_isFilling)
            {
                _selected = Item?.Key;
                Selected?.Invoke(_selected);
            }
        };
        SearchBox.TextChanged += (_, _) => Searched?.Invoke(SearchBox.Text ?? "");
        _ = new HostsPanelKeys(this, List, SearchBox);
        List.Tapped += (_, e) =>
        {
            if (RowOf(e.Source) is { Kind: HostItemKind.Group } group)
            {
                Toggle(group, !group.IsOpen);
            }
        };
        List.DoubleTapped += (_, e) =>
        {
            if (RowOf(e.Source) is { Kind: HostItemKind.Host } host)
            {
                Choose(host, HostAction.Connect);
            }
        };
        List.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            var isPointer = e.TryGetPosition(List, out Point _);
            if ((isPointer ? RowOf(e.Source) : Item) is { } item)
            {
                Menus.Open(item.Key, RowOrList(item), isPointer);
            }
        };
        AddButton.Click += (_, _) => Menus.Open(null, AddButton, atPointer: false);
        _warning = new HostsPanelWarning(WarningArea, WarningText, CheckedButton, SearchBox, () =>
            Act(null, HostAction.Checked)
        );
        _ = new HostsPanelEdge(this, Edge, () => Resized?.Invoke(_width));
    }

    /// <inheritdoc/>
    public event Action? Activated;

    /// <inheritdoc/>
    public event Action<string>? Searched;

    /// <inheritdoc/>
    public event Action<string?>? Selected;

    /// <inheritdoc/>
    public event Action<string, bool>? Toggled;

    /// <inheritdoc/>
    public event Action<string?, HostAction, string?>? Chosen;

    /// <inheritdoc/>
    public event Action<int>? Resized;

    /// <summary>Opens a window over the others.</summary>
    internal Action<Window> Open { get; set; } = _ => { };

    /// <summary>Gives the focus back to the terminal.</summary>
    internal Action Leave { get; set; } = () => { };

    /// <inheritdoc/>
    public Func<string?, IReadOnlyList<HostMenuEntry?>> Menu { get; set; } = _ => [];

    /// <summary>The menus of the rows and the add button.</summary>
    internal HostsPanelMenu Menus { get; }

    /// <summary>The selected row; null for none.</summary>
    internal HostItem? Item => List.SelectedItem as HostItem;

    /// <summary>The window has become active.</summary>
    internal void Activate() => Activated?.Invoke();

    /// <summary>Puts the focus where it was in the panel.</summary>
    internal void FocusAgain()
    {
        if (Item is null || !FocusRow())
        {
            SearchBox.Focus();
        }
    }

    /// <summary>The selected text of the search field.</summary>
    internal string SearchSelection => SearchBox.SelectedText;

    internal void SelectSearch() => SearchBox.SelectAll();

    /// <summary>Puts pasted text in place of the selection of the search field.</summary>
    internal void Insert(string text)
    {
        SearchBox.Focus();
        SearchBox.SelectedText = string.Concat(
            text.Select(each => char.IsControl(each) ? ' ' : each)
        );
    }

    /// <summary>Takes the largest width the window allows: half of its own.</summary>
    internal void LimitWidth(double window) =>
        MaxWidth = Math.Max(HostPanelSettings.Narrowest, window / 2);

    /// <inheritdoc/>
    public void SetShown(bool isShown)
    {
        var hadFocus = IsKeyboardFocusWithin;
        HeldKey.Spend();
        IsVisible = isShown;
        if (isShown)
        {
            PeerTree.Connect(this);
        }
        if (!isShown && hadFocus)
        {
            Leave();
        }
    }

    /// <inheritdoc/>
    public void SetWidth(int width) => Width = _width = Limit(width);

    /// <inheritdoc/>
    public void FocusSearch()
    {
        HeldKey.Spend();
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <inheritdoc/>
    public void Show(HostPanelContent content)
    {
        Menus.CloseOfRow();
        var hadFocus = List.IsKeyboardFocusWithin;
        var before = List.SelectedIndex;
        var offset = List.Scroll?.Offset ?? default;
        _isFilling = true;
        try
        {
            _content = content;
            List.ItemsSource = content.Items;
            var index = Index(_selected);
            if (index < 0 && hadFocus)
            {
                // The row has gone: its neighbor is next, so the keys go on.
                index = Math.Min(before, content.Items.Count - 1);
            }
            List.SelectedIndex = index;
        }
        finally
        {
            _isFilling = false;
        }
        if (_selected != Item?.Key && (hadFocus || _selected is null))
        {
            _selected = Item?.Key;
            Selected?.Invoke(_selected);
        }
        _warning.Show(content.Warning);
        NoteArea.Show(NoteText, content.Note);
        NoteButtons.IsVisible = content.Actions.Count > 0;
        NoteButtons.Children.Clear();
        NoteButtons.Children.AddRange(content.Actions.Select(NoteButton));
        List.UpdateLayout();
        List.Scroll?.Offset = offset;
        if (hadFocus && !FocusRow())
        {
            SearchBox.Focus();
        }
    }

    /// <inheritdoc/>
    public void SelectItem(string key)
    {
        if (Index(key) is >= 0 and var index)
        {
            List.SelectedIndex = index;
            List.ScrollIntoView(index);
        }
    }

    /// <inheritdoc/>
    public IHostEditView Edit(HostEditForm form, HostEditOptions options)
    {
        var dialog = new HostDialog(form, options);
        Open(dialog);
        return dialog;
    }

    /// <inheritdoc/>
    public void Ask(ConfirmQuestion question, Action accepted) =>
        Open(new CloseDialog(question.Title, question.Text, question.Accept, isAccepted =>
            {
                if (isAccepted)
                {
                    accepted();
                }
            }));

    private static int Limit(int width) =>
        Math.Clamp(width, HostPanelSettings.Narrowest, HostPanelSettings.Widest);

    private static HostItem? RowOf(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content as HostItem;

    private int Index(string? key) =>
        key is null
            ? -1
            : _content
                .Items.Select((item, index) => (item, index))
                .Where(each => each.item.Key == key)
                .Select(each => each.index)
                .FirstOrDefault(-1);

    /// <summary>Returns the control of a row, or the list while it has none.</summary>
    internal Control RowOrList(HostItem item) => List.ContainerFromIndex(Index(item.Key)) ?? List;

    /// <summary>Opens or closes a group.</summary>
    internal void Toggle(HostItem group, bool isOpen) => Toggled?.Invoke(group.Key, isOpen);

    private bool FocusRow()
    {
        if (List.SelectedIndex < 0)
        {
            return false;
        }
        List.ScrollIntoView(List.SelectedIndex);
        List.UpdateLayout();
        return List.ContainerFromIndex(List.SelectedIndex)?.Focus(NavigationMethod.Directional)
            == true;
    }

    private Button NoteButton(HostAction action)
    {
        var button = new Button
        {
            Content = Messages.Get(
                action switch
                {
                    HostAction.TryAgain => UiText.ButtonTryAgain,
                    HostAction.StartNew => UiText.ButtonStartNew,
                    _ => UiText.HostMenuNewHost,
                }
            ),
        };
        button.Click += (_, _) => Act(null, action);
        return button;
    }

    internal void Choose(HostItem item, HostAction action) => Act(item.Key, action);

    private void Act(string? key, HostAction action, string? groupId = null)
    {
        // The focus can be in a session or a window afterwards, while the key is still down.
        HeldKey.Spend();
        Chosen?.Invoke(key, action, groupId);
    }

    /// <summary>The first host that shows; null for none.</summary>
    internal HostItem? FirstHost =>
        _content.Items.FirstOrDefault(item => item.Kind == HostItemKind.Host);

    /// <summary>Selects the first host when nothing is selected, and puts the focus in the list.</summary>
    internal void EnterList()
    {
        if (List.SelectedIndex < 0 && _content.Items.Count > 0)
        {
            List.SelectedIndex = FirstHost is { } first ? Index(first.Key) : 0;
        }
        FocusRow();
    }

    /// <summary>Moves from a host to the head of its group.</summary>
    internal void SelectGroup()
    {
        for (var index = List.SelectedIndex; index >= 0; index--)
        {
            if (_content.Items[index].Kind == HostItemKind.Group)
            {
                List.SelectedIndex = index;
                FocusRow();
                return;
            }
        }
    }
}
