using Avalonia.Automation;
using Avalonia.Controls;
using QPortico.App.Connection;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.Ui.Dialogs;

/// <summary>File, Connect: asks where to connect.</summary>
internal sealed partial class ConnectDialog : Window
{
    /// <summary>Creates an empty dialog, for the designer.</summary>
    public ConnectDialog()
        : this(new ConnectForm("", "", ""), [], (_, done) => done(null)) { }

    /// <summary>Creates the dialog; the caller shows it.</summary>
    /// <param name="fields">What the fields start with.</param>
    /// <param name="groups">The groups in which the host can be saved.</param>
    /// <param name="submit">Takes the fields, and a function for the error, or for null to close.</param>
    internal ConnectDialog(
        ConnectForm fields,
        IReadOnlyList<HostGroupChoice> groups,
        Action<ConnectForm, Action<string?>> submit
    )
    {
        InitializeComponent();
        Title = Messages.Get(UiText.ConnectTitle);
        Set(HostLabel, HostBox, UiText.ConnectHost, fields.Host);
        Set(UserLabel, UserBox, UiText.ConnectUser, fields.User);
        Set(PortLabel, PortBox, UiText.ConnectPort, fields.Port);
        Set(NameLabel, NameBox, UiText.HostFieldName, "");
        GroupLabel.Content = Messages.Get(UiText.HostFieldGroup);
        AutomationProperties.SetName(
            GroupBox,
            Mnemonics.Plain(Messages.Get(UiText.HostFieldGroup))
        );
        GroupBox.ItemsSource = groups.Select(group => group.Name).ToList();
        GroupBox.SelectedIndex = groups.Count == 0 ? -1 : 0;
        SaveBox.Content = Messages.Get(UiText.ConnectSave);
        SaveBox.IsCheckedChanged += (_, _) =>
        {
            SaveArea.IsVisible = SaveBox.IsChecked == true;
            if (SaveArea.IsVisible && string.IsNullOrWhiteSpace(NameBox.Text))
            {
                // Without a user and port, which a name cannot have.
                NameBox.Text = Destination.Parse(HostBox.Text?.Trim() ?? "")?.Host;
            }
        };
        HintText.Text = Messages.Get(UiText.ConnectHint);
        AutomationProperties.SetHelpText(UserBox, HintText.Text);
        AutomationProperties.SetHelpText(PortBox, HintText.Text);
        ConnectButton.Content = Messages.Get(UiText.ButtonConnect);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        CancelButton.Click += (_, _) => Close();
        ConnectButton.Click += (_, _) =>
        {
            // A host is saved before the connection starts. Nothing else can be chosen until then.
            ConnectButton.IsEnabled = CancelButton.IsEnabled = false;
            submit(
                new ConnectForm(HostBox.Text ?? "", UserBox.Text ?? "", PortBox.Text ?? "")
                {
                    Save =
                        SaveBox.IsChecked == true
                            ? new SaveForm(
                                NameBox.Text ?? "",
                                GroupBox.SelectedIndex < 0
                                    ? null
                                    : groups[GroupBox.SelectedIndex].Id
                            )
                            : null,
                },
                error =>
                {
                    ConnectButton.IsEnabled = CancelButton.IsEnabled = true;
                    ErrorArea.Show(ErrorText, error);
                    if (error is null)
                    {
                        Close();
                    }
                }
            );
        };
        Opened += (_, _) => HostBox.Focus();
    }

    private static void Set(Label label, TextBox box, UiText name, string text)
    {
        label.Content = Messages.Get(name);
        AutomationProperties.SetName(box, Mnemonics.Plain(Messages.Get(name)));
        box.Text = text;
    }
}
