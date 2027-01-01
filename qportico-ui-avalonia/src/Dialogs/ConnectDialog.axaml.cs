using Avalonia.Automation;
using Avalonia.Controls;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.Ui.Dialogs;

/// <summary>File, Connect: asks where to connect.</summary>
internal sealed partial class ConnectDialog : Window
{
    /// <summary>Creates an empty dialog, for the designer.</summary>
    public ConnectDialog()
        : this(new ConnectForm("", "", ""), _ => null) { }

    /// <summary>Creates the dialog; the caller shows it.</summary>
    /// <param name="fields">What the fields start with.</param>
    /// <param name="submit">Takes the fields; returns the error, or null to close.</param>
    internal ConnectDialog(ConnectForm fields, Func<ConnectForm, string?> submit)
    {
        InitializeComponent();
        Title = Messages.Get(UiText.ConnectTitle);
        Set(HostLabel, HostBox, UiText.ConnectHost, fields.Host);
        Set(UserLabel, UserBox, UiText.ConnectUser, fields.User);
        Set(PortLabel, PortBox, UiText.ConnectPort, fields.Port);
        HintText.Text = Messages.Get(UiText.ConnectHint);
        AutomationProperties.SetHelpText(UserBox, HintText.Text);
        AutomationProperties.SetHelpText(PortBox, HintText.Text);
        ConnectButton.Content = Messages.Get(UiText.ButtonConnect);
        CancelButton.Content = Messages.Get(UiText.ButtonCancel);
        CancelButton.Click += (_, _) => Close();
        ConnectButton.Click += (_, _) =>
        {
            var error = submit(
                new ConnectForm(HostBox.Text ?? "", UserBox.Text ?? "", PortBox.Text ?? "")
            );
            ErrorText.Text = error;
            ErrorText.IsVisible = error is not null;
            if (error is null)
            {
                Close();
            }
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
