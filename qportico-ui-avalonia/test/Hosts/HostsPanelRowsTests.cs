using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.View;
using QPortico.Ui.Hosts;

namespace QPortico.Ui.Tests.Hosts;

/// <summary>The rows are replaced while the menu of one of them is open.</summary>
public sealed class HostsPanelRowsTests : IDisposable
{
    /// <summary>More rows than the panel shows.</summary>
    private static readonly HostList _list = new(
        [],
        [
            .. Enumerable
                .Range(0, 60)
                .Select(i => new SavedHost(
                    $"{1000000000000000 + i}",
                    $"Gate {i:00}",
                    "gate.example"
                )),
        ]
    );

    private readonly WindowFixture _fixture = new(hosts: _list);

    // The window becomes active, which ends the hold of a key.
    public HostsPanelRowsTests() => Dispatcher.UIThread.RunJobs();

    private MainWindow Window => _fixture.Window;

    private HostsPanel Panel => (HostsPanel)Window.Hosts;

    private ListBox List => Panel.FindControl<ListBox>("List")!;

    private object? Focused => Window.FocusManager!.GetFocusedElement();

    private IReadOnlyList<HostItem> Items => [.. List.Items.Cast<HostItem>()];

    /// <summary>The keys of the rows as they stand on the screen.</summary>
    private IEnumerable<string> Drawn =>
        List.GetVisualDescendants()
            .OfType<ListBoxItem>()
            .OrderBy(row => row.Bounds.Y)
            .Select(row => ((HostItem)row.Content!).Key);

    public void Dispose() => _fixture.Dispose();

    /// <summary>The toolkit closes a menu as it takes out its row, and the focus then goes back to the list.</summary>
    [AvaloniaTheory]
    [InlineData("more", false)]
    [InlineData("more", true)]
    [InlineData("last", false)]
    [InlineData("fewer", false)]
    [InlineData("gone", false)]
    [InlineData("gone", true)]
    [InlineData("away", true)]
    public void New_rows_close_the_menu_of_a_row_and_keep_the_focus(string change, bool atPointer)
    {
        if (change == "last")
        {
            Panel.Show(new HostPanelContent([.. Items.Take(5)], null, []));
        }
        var menu = OpenMenu(atPointer);
        var index = List.SelectedIndex;
        if (change == "away")
        {
            List.Scroll!.Offset = new Vector(0, 1500);
            List.UpdateLayout();
            // The height of a row depends on the font. The row with the focus stays in the tree.
            Assert.DoesNotContain(Items[index + 1].Key, Drawn);
        }
        IReadOnlyList<HostItem> rows = change switch
        {
            "more" or "last" or "away" =>
            [
                Items[0],
                Items[^1] with
                {
                    Key = "new",
                    Name = "New",
                },
                .. Items.Skip(1),
            ],
            "fewer" => [.. Items.Take(index + 2)],
            _ => [.. Items.Where(item => item != Panel.Item)],
        };

        Panel.Show(new HostPanelContent(rows, "A note", []));

        Assert.False(menu.IsOpen);
        var selected = change == "gone" ? rows[index] : rows.Single(item => item.Name == "Gate 03");
        Assert.Equal(selected, Panel.Item);
        Assert.Equal(selected, Assert.IsType<ListBoxItem>(Focused).Content);
        Assert.Equal("A note", Panel.FindControl<TextBlock>("NoteText")!.Text);
        var drawn = Drawn.ToList();
        var first = rows.TakeWhile(item => item.Key != drawn[0]).Count();
        Assert.Equal(rows.Skip(first).Take(drawn.Count).Select(item => item.Key), drawn);
    }

    [AvaloniaFact]
    public async Task A_login_that_ends_while_a_menu_is_open_adds_its_recent_host()
    {
        var menu = OpenMenu(atPointer: false);
        var before = Items.Count;

        _fixture.Controller.Open(Destination.Parse("river")!);
        await Wait.Until(() => Items.Count > before);

        Assert.False(menu.IsOpen);
        Assert.Contains(Items, item => item.Name == "river");
    }

    /// <summary>It does not belong to a row.</summary>
    [AvaloniaFact]
    public void New_rows_leave_the_menu_of_the_add_button_open()
    {
        Panel.Menus.Open(null, Panel.FindControl<Button>("AddButton")!, atPointer: false);

        Panel.Show(new HostPanelContent([.. Items.Skip(5)], null, []));

        Assert.True(Panel.Menus.Last!.IsOpen);
        Panel.Menus.Last.Close();
    }

    /// <summary>The menu of a saved host in the middle of the list, as a window of its own.</summary>
    private ContextMenu OpenMenu(bool atPointer)
    {
        _fixture.Choose(CommandId.OpenSavedHost);
        Panel.SelectItem(Items.Single(item => item.Name == "Gate 03").Key);
        Panel.EnterList();
        var row = Panel.Item!;
        HeadlessApplication.WithPopupWindows(() =>
            Panel.Menus.Open(row.Key, Panel.RowOrList(row), atPointer)
        );
        Assert.True(Panel.Menus.Last!.IsOpen);
        return Panel.Menus.Last;
    }
}
