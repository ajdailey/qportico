using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Config;
using QPortico.Core.Util.Os;
using QPortico.Ui.Dialogs;

namespace QPortico.Ui.Tests.Dialogs;

/// <summary>The list of fonts in the Preferences dialog, which is filled while the dialog is open.</summary>
public sealed class FontBoxListTests : IDisposable
{
    private const string _waiting = "Reading the installed fonts...";

    private PreferencesDialog? _dialog;
    private Preferences? _chosen;

    private ComboBox Box => _dialog!.FindControl<ComboBox>("FontBox")!;

    public void Dispose() => _dialog?.Close();

    [AvaloniaFact]
    public void Until_the_fonts_are_known_it_has_the_default_and_the_chosen_one()
    {
        Open("Mock B");

        Assert.Equal(["Default", "Mock B", _waiting], Entries());
        Assert.Equal("Mock B", Box.SelectedItem);
        Assert.Equal("Mock B", Ok());
    }

    [AvaloniaFact]
    public void The_fonts_come_and_the_choice_stays()
    {
        Open("Mock B");

        _dialog!.ShowFonts(["Mock A", "Mock B", "Mock C"]);

        Assert.Equal(["Default", "Mock A", "Mock B", "Mock C"], Entries());
        Assert.Equal("Mock B", Box.SelectedItem);
        Box.SelectedItem = "Mock C";
        Assert.Equal("Mock C", Ok());
    }

    [AvaloniaFact]
    public void A_choice_made_meanwhile_stays()
    {
        Open("Mock B");
        Box.SelectedIndex = 0;

        _dialog!.ShowFonts(["Mock A", "Mock B"]);

        Assert.Equal("Default", Box.SelectedItem);
        Assert.Null(Ok());
    }

    [AvaloniaFact]
    public void A_font_that_is_not_installed_stays_with_a_mark()
    {
        Open("Mock Gone", isRefused: true);
        Assert.Equal("Mock Gone (not available)", Box.SelectedItem);

        _dialog!.ShowFonts(["Mock A"]);

        Assert.Equal(["Default", "Mock Gone (not available)", "Mock A"], Entries());
        Assert.Equal("Mock Gone (not available)", Box.SelectedItem);
        Assert.Equal("Mock Gone", Ok());
    }

    /// <summary>The system does not tell upper from lower case in the name of a font.</summary>
    [AvaloniaFact]
    public void The_spelling_of_the_settings_stays()
    {
        Open("mock a");

        _dialog!.ShowFonts(["Mock A"]);

        Assert.Equal(["Default", "mock a"], Entries());
        Assert.Equal("mock a", Ok());
    }

    /// <summary>A name is text of whoever made the font.</summary>
    [AvaloniaFact]
    public void A_strange_name_shows_as_it_is()
    {
        Open(null);

        _dialog!.ShowFonts(["_Mock_A", "Mock \u202e B"]);

        Assert.Equal(["Default", "_Mock_A", "Mock <U+202E> B"], Entries());
        Box.SelectedIndex = 2;
        Assert.Equal("Mock \u202e B", Ok());
    }

    [AvaloniaFact]
    public void An_open_list_changes_once_it_closes()
    {
        Open("Mock B");
        Box.IsDropDownOpen = true;

        _dialog!.ShowFonts(["Mock A", "Mock B"]);
        Assert.Equal(["Default", "Mock B", _waiting], Entries());
        Box.IsDropDownOpen = false;

        Assert.Equal(["Default", "Mock A", "Mock B"], Entries());
        Assert.Equal("Mock B", Box.SelectedItem);
    }

    [AvaloniaFact]
    public void Arrow_keys_and_first_letters_choose_and_the_waiting_line_cannot_be_chosen()
    {
        Open(null);
        Box.Focus();
        Press(PhysicalKey.ArrowDown);
        Assert.Equal("Default", Box.SelectedItem);
        _dialog!.ShowFonts(["Anno Mono", "Mock Mono", "Zeta Mono"]);

        Press(PhysicalKey.ArrowDown);
        Assert.Equal("Anno Mono", Box.SelectedItem);
        _dialog.KeyTextInput("z");

        Assert.Equal("Zeta Mono", Box.SelectedItem);
        Assert.Equal("Zeta Mono", Ok());
    }

    [AvaloniaFact]
    public void A_screen_reader_gets_the_name_of_the_list_and_the_font()
    {
        Open("Mock Gone", isRefused: true);

        var peer = ControlAutomationPeer.CreatePeerForElement(Box);

        Assert.Equal("Font", peer.GetName());
        Assert.Equal(
            "Mock Gone (not available)",
            Assert.IsAssignableFrom<IValueProvider>(peer).Value
        );
    }

    /// <summary>Only the lines that show get a control.</summary>
    [AvaloniaFact]
    public void Hundreds_of_fonts_open_as_few_lines()
    {
        Open("Mock 500");
        _dialog!.ShowFonts([.. Enumerable.Range(0, 2000).Select(each => $"Mock {each}")]);

        Box.IsDropDownOpen = true;
        _dialog.UpdateLayout();

        Assert.InRange(Box.GetRealizedContainers().Count(), 1, 100);
        Assert.Equal("Mock 500", Box.SelectedItem);
    }

    private IEnumerable<object?> Entries() =>
        Box.Items.Select(each => each is ComboBoxItem line ? line.Content : each);

    private void Press(PhysicalKey key) => _dialog!.KeyPressQwerty(key, RawInputModifiers.None);

    private void Open(string? family, bool isRefused = false)
    {
        _dialog = new PreferencesDialog(
            Preferences.Of(new Settings()) with
            {
                FontFamily = family,
            },
            new LinuxTraits(),
            choice =>
            {
                _chosen = choice;
                return null;
            },
            isRefused
        );
        _dialog.Show();
        _dialog.UpdateLayout();
    }

    private string? Ok()
    {
        WindowFixture.Click(_dialog!.FindControl<Button>("OkButton")!);
        return _chosen!.FontFamily;
    }
}
