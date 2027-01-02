using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using QPortico.App.Hosts;
using QPortico.App.View;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;

namespace QPortico.Ui.Tests.Dialogs;

public sealed class HostDialogTests
{
    private static readonly HostGroupChoice[] _groups =
    [
        new(null, "No group"),
        new("aaaaaaaaaaaaaaaa", "Databases"),
    ];

    [AvaloniaFact]
    public void The_fields_go_in_and_out()
    {
        var form = new HostEditForm("Main", "db.example", "ann", "22")
        {
            GroupId = _groups[1].Id,
            IsFavorite = true,
        };
        var (dialog, submitted) = Show(form, new HostEditOptions("mock") { Groups = _groups });
        AccessKeys.CheckControls(dialog);

        Save(dialog);
        Box(dialog, "UserBox").Text = "";
        dialog.FindControl<ComboBox>("GroupBox")!.SelectedIndex = 0;
        dialog.FindControl<CheckBox>("FavoriteBox")!.IsChecked = false;
        Save(dialog);

        Assert.Equal(
            [form, form with { User = "", GroupId = null, IsFavorite = false }],
            submitted
        );
        Assert.True(dialog.IsVisible);
        dialog.CloseWindow();
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public void Showing_it_is_no_change_and_typing_is_one()
    {
        var dialog = new HostDialog(
            new HostEditForm("Main", "db.example", "ann", "22"),
            new HostEditOptions("mock") { Groups = _groups }
        );
        List<HostEditForm> changes = [];
        dialog.Edited += changes.Add;
        dialog.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(changes);
            Box(dialog, "AddressBox").Text = "new.example";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("new.example", Assert.Single(changes).Address);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void A_group_has_no_address_and_no_group()
    {
        var (dialog, _) = Show(new HostEditForm("Main", "", "", ""), new HostEditOptions("mock"));

        foreach (var name in new[] { "GroupBox", "FavoriteBox", "AddressBox", "GroupLabel" })
        {
            Assert.False(dialog.FindControl<Control>(name)!.IsEffectivelyVisible);
        }
        AccessKeys.CheckControls(dialog);
        dialog.Close();
    }

    /// <summary>"No group" in its place would save the host without the settings of the group.</summary>
    [AvaloniaFact]
    public void A_missing_group_has_to_be_replaced_before_a_save()
    {
        var (dialog, submitted) = Show(
            new HostEditForm("Main", "db.example", "", "") { GroupId = "bbbbbbbbbbbbbbbb" },
            new HostEditOptions("mock")
            {
                Groups = _groups,
                Flaws = HostFlaws.Group,
                Error = "why",
            }
        );
        var group = dialog.FindControl<ComboBox>("GroupBox")!;
        Assert.Contains("flawed", group.Classes);
        Assert.Same(group, dialog.FocusManager!.GetFocusedElement());
        Assert.Equal(-1, group.SelectedIndex);

        Save(dialog);
        Assert.Empty(submitted);
        group.SelectedIndex = 0;
        Save(dialog);

        Assert.Null(Assert.Single(submitted).GroupId);
        dialog.Close();
    }

    [AvaloniaFact]
    public void An_error_marks_its_field_and_moves_the_focus_there()
    {
        var (dialog, _) = Show(
            new HostEditForm("Main", "", "", ""),
            new HostEditOptions("mock") { Groups = _groups }
        );

        var reader = new ScreenReader(dialog);

        dialog.ShowError("mock reason", HostFlaws.Address);

        Assert.Equal(["mock reason"], reader.Said);
        Assert.Same(Box(dialog, "AddressBox"), dialog.FocusManager!.GetFocusedElement());
        Assert.Contains("flawed", Box(dialog, "AddressBox").Classes);
        Assert.Equal("mock reason", dialog.FindControl<TextBlock>("ErrorText")!.Text);
        dialog.ShowError(null, HostFlaws.None);

        Assert.DoesNotContain("flawed", Box(dialog, "AddressBox").Classes);
        Assert.False(dialog.FindControl<LiveArea>("ErrorArea")!.IsOpen);
        dialog.Close();
    }

    [AvaloniaFact]
    public void A_screen_reader_gets_the_source_of_a_value()
    {
        var (dialog, _) = Show(
            new HostEditForm("Main", "", "", ""),
            new HostEditOptions("mock") { Groups = _groups }
        );

        dialog.ShowSources(new HostSourceTexts("", "Empty: me, the default", "b"));

        var user = Box(dialog, "UserBox");
        Assert.Equal("User:", ControlAutomationPeer.CreatePeerForElement(user).GetName());
        Assert.Equal("Empty: me, the default", AutomationProperties.GetHelpText(user));
        Assert.False(dialog.FindControl<TextBlock>("AddressSource")!.IsVisible);
        dialog.Close();
    }

    private static (HostDialog Dialog, List<HostEditForm> Submitted) Show(
        HostEditForm form,
        HostEditOptions options
    )
    {
        var dialog = new HostDialog(form, options);
        List<HostEditForm> submitted = [];
        dialog.Submitted += submitted.Add;
        dialog.Show();
        return (dialog, submitted);
    }

    private static TextBox Box(HostDialog dialog, string name) =>
        dialog.FindControl<TextBox>(name)!;

    private static void Save(HostDialog dialog) =>
        WindowFixture.Click(dialog.FindControl<Button>("SaveButton")!);
}
