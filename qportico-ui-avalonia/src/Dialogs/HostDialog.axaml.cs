using Avalonia.Automation;
using Avalonia.Controls;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.Ui.Dialogs;

/// <summary>Edits a saved host, or a group, which has no address and no group of its own.</summary>
internal sealed partial class HostDialog : Window, IHostEditView
{
    private readonly IReadOnlyList<HostGroupChoice> _groups;
    private HostEditForm _last;

    /// <summary>Creates an empty window, for the designer.</summary>
    public HostDialog()
        : this(new HostEditForm("", "", "", ""), new HostEditOptions("") { Groups = [] }) { }

    /// <summary>Creates the window; the caller shows it.</summary>
    /// <param name="form">What the fields start with.</param>
    /// <param name="options">What it has.</param>
    internal HostDialog(HostEditForm form, HostEditOptions options)
    {
        InitializeComponent();
        Title = options.Title;
        Set(NameLabel, NameBox, UiText.HostFieldName);
        Set(GroupLabel, GroupBox, UiText.HostFieldGroup);
        Set(AddressLabel, AddressBox, UiText.HostFieldAddress);
        Set(UserLabel, UserBox, UiText.HostFieldUser);
        Set(PortLabel, PortBox, UiText.HostFieldPort);
        FavoriteBox.Content = Messages.Get(UiText.HostFieldFavorite);
        AutomationProperties.SetName(
            FavoriteBox,
            Mnemonics.Plain(Messages.Get(UiText.HostFieldFavorite))
        );
        SaveButton.Content = Messages.Get(UiText.ButtonSave);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        _groups = options.Groups ?? [];
        foreach (
            var control in new Control[]
            {
                GroupLabel,
                GroupBox,
                FavoriteBox,
                AddressLabel,
                AddressArea,
            }
        )
        {
            control.IsVisible = options.Groups is not null;
        }
        (NameBox.Text, AddressBox.Text) = (form.Name, form.Address);
        (UserBox.Text, PortBox.Text) = (form.User, form.Port);
        FavoriteBox.IsChecked = form.IsFavorite;
        GroupBox.ItemsSource = _groups.Select(group => group.Name).ToList();
        // A group that is missing or damaged leaves the field empty, and saving asks for a choice.
        GroupBox.SelectedIndex = _groups.ToList().FindIndex(group => group.Id == form.GroupId);
        foreach (var box in new[] { NameBox, AddressBox, UserBox, PortBox })
        {
            box.TextChanged += (_, _) => Change();
        }
        GroupBox.SelectionChanged += (_, _) => Change();
        ShowSources(new HostSourceTexts("", "", ""));
        ShowError(options.Error, options.Flaws);
        SaveButton.Click += (_, _) => Submit();
        CancelButton.Click += (_, _) => Close();
        Opened += (_, _) => (Flawed(options.Flaws) ?? NameBox).Focus();
        _last = Form;
        Closed += (_, _) => Ended?.Invoke();
    }

    /// <inheritdoc/>
    public event Action<HostEditForm>? Edited;

    /// <inheritdoc/>
    public event Action<HostEditForm>? Submitted;

    /// <inheritdoc/>
    public event Action? Ended;

    private HostEditForm Form =>
        new(NameBox.Text ?? "", AddressBox.Text ?? "", UserBox.Text ?? "", PortBox.Text ?? "")
        {
            GroupId = GroupBox.SelectedIndex < 0 ? null : _groups[GroupBox.SelectedIndex].Id,
            IsFavorite = FavoriteBox.IsChecked == true,
        };

    /// <inheritdoc/>
    public void ShowSources(HostSourceTexts texts)
    {
        Show(AddressSource, AddressBox, texts.Address);
        Show(UserSource, UserBox, texts.User);
        Show(PortSource, PortBox, texts.Port);
    }

    /// <inheritdoc/>
    public void ShowError(string? text, HostFlaws fields)
    {
        ErrorArea.Show(ErrorText, text);
        foreach (var (box, flaw) in Boxes)
        {
            box.Classes.Set("flawed", fields.HasFlag(flaw));
        }
        if (Flawed(fields) is { } first)
        {
            // The error leaves the fields less room, and the focus scrolls to the field.
            UpdateLayout();
            first.Focus();
        }
    }

    /// <inheritdoc/>
    public void SetSaving(bool isSaving) => SaveButton.IsEnabled = !isSaving;

    /// <inheritdoc/>
    public void CloseWindow() => Close();

    private IEnumerable<(Control Box, HostFlaws Flaw)> Boxes =>
        [
            (NameBox, HostFlaws.Name),
            (GroupBox, HostFlaws.Group),
            (AddressBox, HostFlaws.Address),
            (UserBox, HostFlaws.User),
            (PortBox, HostFlaws.Port),
        ];

    private Control? Flawed(HostFlaws fields) =>
        Boxes.FirstOrDefault(each => fields.HasFlag(each.Flaw)).Box;

    private void Submit()
    {
        if (GroupBox.IsVisible && GroupBox.SelectedIndex < 0)
        {
            ShowError(Messages.Get(UiText.HostGroupNeeded), HostFlaws.Group);
            return;
        }
        Submitted?.Invoke(Form);
    }

    private void Change()
    {
        // The boxes tell their first text too, and late.
        if (Form is var now && now != _last)
        {
            _last = now;
            Edited?.Invoke(now);
        }
    }

    private static void Set(Label label, Control box, UiText name)
    {
        label.Content = Messages.Get(name);
        AutomationProperties.SetName(box, Mnemonics.Plain(Messages.Get(name)));
    }

    private static void Show(TextBlock line, TextBox box, string text)
    {
        line.Text = text;
        line.IsVisible = text.Length > 0;
        AutomationProperties.SetHelpText(box, text);
    }
}
