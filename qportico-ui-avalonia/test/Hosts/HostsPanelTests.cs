using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.Hosts;
using QPortico.Core.Util.Os;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Hosts;
using QPortico.Ui.Session;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Hosts;

/// <summary>Keys, focus and mouse in the panel with the hosts, in the real window.</summary>
public sealed class HostsPanelTests : IDisposable
{
    private static readonly HostGroup _databases = new("aaaaaaaaaaaaaaaa", "Data_bases");

    private static readonly HostList _list = new(
        [_databases],
        [
            new("1111111111111111", "Main", "db.example") { GroupId = _databases.Id },
            new("2222222222222222", "Gate", "gate.example"),
        ]
    );

    private readonly WindowFixture _fixture = new(hosts: _list);

    private MainWindow Window => _fixture.Window;

    private HostsPanel Panel => (HostsPanel)Window.Hosts;

    private TextBox Search => Panel.FindControl<TextBox>("SearchBox")!;

    private ListBox List => Panel.FindControl<ListBox>("List")!;

    private string? Row => (List.SelectedItem as App.View.HostItem)?.Name;

    private object? Focused => Window.FocusManager!.GetFocusedElement();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void The_shortcut_shows_it_ready_for_a_search_and_hides_it()
    {
        Assert.True(Panel.IsVisible);

        Press(PhysicalKey.B, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(Panel.IsVisible);
        Release(PhysicalKey.B);
        Press(PhysicalKey.B, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.True(Panel.IsVisible);
        Assert.Same(Search, Focused);
    }

    [AvaloniaFact]
    public async Task Hiding_it_and_Escape_give_the_focus_to_the_terminal()
    {
        await _fixture.Open();
        Assert.IsType<TerminalControl>(Focused);
        OpenSaved();
        Assert.Same(Search, Focused);

        Window.KeyTextInput("ga");
        Press(PhysicalKey.Escape);
        Assert.Equal("", Search.Text ?? "");
        Assert.Same(Search, Focused);
        Release(PhysicalKey.Escape);
        Press(PhysicalKey.Escape);
        Assert.IsType<TerminalControl>(Focused);

        OpenSaved();
        Press(PhysicalKey.B, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.IsType<TerminalControl>(Focused);
    }

    [AvaloniaFact]
    public void The_arrows_move_from_the_search_through_the_list()
    {
        OpenSaved();

        Press(PhysicalKey.ArrowDown);
        Assert.Equal("Main", Row);
        Assert.IsType<ListBoxItem>(Focused);
        Press(PhysicalKey.ArrowDown);
        Assert.Equal("No group", Row);
        Press(PhysicalKey.ArrowUp);
        Press(PhysicalKey.ArrowLeft);
        Assert.Equal("Data_bases", Row);
        Press(PhysicalKey.ArrowLeft);

        Assert.Equal(["Data_bases", "No group", "Gate"], Names);
        Assert.Equal("Data_bases", Row);
        Assert.IsType<ListBoxItem>(Focused);
        Press(PhysicalKey.ArrowRight);
        Assert.Equal(["Data_bases", "Main", "No group", "Gate"], Names);
        Press(PhysicalKey.Enter);
        Assert.Equal(["Data_bases", "No group", "Gate"], Names);
        Press(PhysicalKey.Escape);
        Assert.Same(Search, Focused);
    }

    /// <summary>One press is one session, however long the key is down.</summary>
    [AvaloniaFact]
    public async Task A_held_Enter_opens_one_session()
    {
        OpenSaved();
        Window.KeyTextInput("gate");
        Assert.Equal(["No group", "Gate"], Names);

        for (var repeat = 0; repeat < 5; repeat++)
        {
            Press(PhysicalKey.Enter);
        }
        await Task.Run(_fixture.Ssh.NextConnection);

        Assert.Single(Sessions);
        Assert.Equal("gate.example", _fixture.Ssh.Target!.Host);
        Assert.IsType<TerminalControl>(Focused);
    }

    /// <summary>Otherwise Enter would connect to a host that nobody has looked for.</summary>
    [AvaloniaFact]
    public void Enter_without_a_search_connects_to_nothing()
    {
        OpenSaved();

        Press(PhysicalKey.Enter);

        Assert.Empty(Sessions);
    }

    /// <summary>A line meant for the search must not run on a host.</summary>
    [AvaloniaFact]
    public async Task Letters_typed_in_the_list_go_to_the_search_and_not_to_the_host()
    {
        var (shell, _) = await _fixture.Open();
        OpenSaved();
        Press(PhysicalKey.ArrowDown);

        Window.KeyTextInput("g");
        Assert.Same(Search, Focused);
        Window.KeyTextInput("ate");
        Assert.Equal("gate", Search.Text);

        Press(PhysicalKey.Escape);
        Release(PhysicalKey.Escape);
        Press(PhysicalKey.Escape);
        Window.KeyTextInput("marker");
        await Wait.Until(() => shell.Input.Length > 0);
        Assert.StartsWith("m", shell.Input, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_edit_menu_works_on_the_search_while_it_has_the_focus()
    {
        var (shell, _) = await _fixture.Open();
        await Window.Clipboard!.SetTextAsync("gate");
        OpenSaved();

        Press(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
        await Wait.Until(() => Search.Text == "gate");

        Assert.Equal("", shell.Input);
    }

    [AvaloniaFact]
    public void The_keys_of_the_list_edit_and_delete()
    {
        OpenSaved();
        Press(PhysicalKey.ArrowDown);

        Press(PhysicalKey.F2);
        var edit = Dialog<HostDialog>();
        Assert.Equal("Edit Host: Main", edit.Title);
        edit.Close();
        Press(PhysicalKey.Delete);
        var question = Dialog<CloseDialog>();
        question.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        Assert.False(question.IsVisible);
        Assert.Contains("Main", Names);
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.F10, RawInputModifiers.Shift)]
    [InlineData(PhysicalKey.ContextMenu, RawInputModifiers.None)]
    public void The_menu_opens_with_the_keyboard_and_gives_the_focus_back(
        PhysicalKey key,
        RawInputModifiers held
    )
    {
        OpenSaved();
        Press(PhysicalKey.ArrowDown);

        Press(key, held);
        Window.KeyReleaseQwerty(key, held);

        var menu = Assert.IsType<ContextMenu>(Panel.Menus.Last);
        Assert.True(menu.IsOpen);
        AccessKeys.Check(menu.Items.OfType<MenuItem>().Where(item => item.Items.Count == 0));
        var move = menu.Items.OfType<MenuItem>().Single(item => item.Items.Count > 0);
        Assert.Equal("Data__bases", ((MenuItem)move.Items[1]!).Header);
        menu.Close();
        Assert.Equal("Main", Row);
        Assert.True(List.IsKeyboardFocusWithin);
    }

    [AvaloniaFact]
    public async Task A_double_click_connects_and_a_click_on_a_group_closes_it()
    {
        Click("Data_bases", 1);
        Assert.Equal(["Data_bases", "No group", "Gate"], Names);

        Click("Gate", 1);
        Assert.Equal("Gate", Row);
        Assert.Empty(Sessions);
        Click("Gate", 2);
        await Task.Run(_fixture.Ssh.NextConnection);

        Assert.Single(Sessions);
    }

    [AvaloniaFact]
    public void A_screen_reader_gets_each_row_whole()
    {
        Assert.Equal(
            [
                "Data_bases, 1, open",
                "Main, db.example, group Data_bases",
                "No group, 1, open",
                "Gate, gate.example",
            ],
            List.GetVisualDescendants()
                .OfType<ListBoxItem>()
                .Select(item => ControlAutomationPeer.CreatePeerForElement(item).GetName())
        );
        Assert.Equal(
            ["Search hosts", "New host or group", "Hosts"],
            new Control[] { Search, Panel.FindControl<Button>("AddButton")!, List }.Select(
                control => ControlAutomationPeer.CreatePeerForElement(control).GetName()
            )
        );
    }

    /// <summary>A view for every host would hold the UI thread for seconds.</summary>
    /// <summary>A screen reader goes from the focused field up to the window, and names nothing when it does not get there.</summary>
    [AvaloniaFact]
    public void A_screen_reader_finds_the_search_after_the_panel_was_hidden()
    {
        var reader = new ScreenReader(Window);
        OpenSaved();
        Assert.True(reader.Finds(Search));

        Press(PhysicalKey.B, RawInputModifiers.Control | RawInputModifiers.Shift);
        Release(PhysicalKey.B);
        reader.Read();
        OpenSaved();

        Assert.Same(Search, Focused);
        Assert.True(reader.Finds(Search));
    }

    [AvaloniaFact]
    public async Task Five_thousand_hosts_make_views_for_the_visible_rows_only()
    {
        var hosts = Enumerable
            .Range(0, HostRules.MostHosts)
            .Select(number => new SavedHost(
                number.ToString("x16", System.Globalization.CultureInfo.InvariantCulture),
                $"Host {number}",
                "host.example"
            ));
        using var fixture = new WindowFixture(hosts: new HostList([], [.. hosts]));
        var list = ((HostsPanel)fixture.Window.Hosts).FindControl<ListBox>("List")!;
        await Wait.Until(() => list.ItemCount == HostRules.MostHosts + 1);
        fixture.Window.UpdateLayout();

        Assert.InRange(list.GetVisualDescendants().OfType<HostRowView>().Count(), 5, 60);
    }

    [AvaloniaFact]
    public void On_macOS_the_keys_have_Cmd()
    {
        using var mac = new WindowFixture(new MacTraits(), hosts: _list);
        var panel = (HostsPanel)mac.Window.Hosts;

        mac.Window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Meta);
        Assert.False(panel.IsVisible);
        mac.Window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.Meta);

        Assert.True(panel.IsVisible);
        Assert.Same(
            panel.FindControl<TextBox>("SearchBox"),
            mac.Window.FocusManager!.GetFocusedElement()
        );
    }

    private IEnumerable<string> Names =>
        List.Items.OfType<App.View.HostItem>().Select(item => item.Name);

    private IReadOnlyList<SessionView> Sessions =>
        Window.GetVisualDescendants().OfType<SessionTabs>().Single().Sessions;

    private void OpenSaved() => _fixture.Choose(CommandId.OpenSavedHost);

    private T Dialog<T>()
        where T : Window => Window.OwnedWindows.OfType<T>().Single();

    private void Press(PhysicalKey key, RawInputModifiers held = RawInputModifiers.None) =>
        Window.KeyPressQwerty(key, held);

    private void Release(PhysicalKey key) => Window.KeyReleaseQwerty(key, RawInputModifiers.None);

    private void Click(string name, int times)
    {
        Window.UpdateLayout();
        var row = List.GetVisualDescendants()
            .OfType<HostRowView>()
            .First(view =>
                view.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == name)
            );
        var place = row.TranslatePoint(new Point(40, row.Bounds.Height / 2), Window)!.Value;
        Window.Click(place, times);
    }
}
