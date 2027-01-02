using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.Hosts;
using QPortico.App.View;
using QPortico.Ui.Hosts;
using QPortico.Ui.Platform;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Hosts;

/// <summary>The width of the panel with the hosts, and the warning in it.</summary>
public sealed class HostsPanelEdgeTests : IDisposable
{
    private readonly WindowFixture _fixture = new(
        hosts: new HostList([], [new("1111111111111111", "Main", "db.example")])
    );

    private readonly List<int> _saved = [];

    public HostsPanelEdgeTests() => Panel.Resized += _saved.Add;

    private MainWindow Window => _fixture.Window;

    private HostsPanel Panel => (HostsPanel)Window.Hosts;

    private Thumb Edge => Panel.FindControl<Thumb>("Edge")!;

    private object? Focused => Window.FocusManager!.GetFocusedElement();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void The_width_stays_within_half_of_the_window()
    {
        Drag(200);
        Assert.Equal(460, Panel.Bounds.Width);
        Drag(200);
        Assert.Equal(480, Panel.Bounds.Width);
        Drag(-500);
        Assert.Equal(180, Panel.Bounds.Width);
        Drag(200);

        Window.Width = 500;
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        Assert.Equal(250, Panel.Bounds.Width);
    }

    [AvaloniaFact]
    public void Tab_gets_to_the_edge_after_the_list_and_shows_it()
    {
        _fixture.Choose(CommandId.OpenSavedHost);
        Press(PhysicalKey.ArrowDown);
        Assert.IsType<ListBoxItem>(Focused);
        Assert.Equal(Colors.Transparent, Color());

        Press(PhysicalKey.Tab);

        Assert.Same(Edge, Focused);
        Assert.NotEqual(Colors.Transparent, Color());
        Assert.Equal("Width of the hosts panel", AutomationProperties.GetName(Edge));
        Assert.NotEmpty(AutomationProperties.GetHelpText(Edge)!);
        Press(PhysicalKey.Escape);
        Assert.Same(Panel.FindControl<TextBox>("SearchBox"), Focused);

        Color Color() =>
            (
                (ISolidColorBrush)Edge.GetVisualDescendants().OfType<Border>().First().Background!
            ).Color;
    }

    [AvaloniaFact]
    public void The_arrow_keys_change_the_width_within_the_limits_and_save_it_once()
    {
        Edge.Focus(NavigationMethod.Tab);

        Press(PhysicalKey.ArrowRight);
        Press(PhysicalKey.ArrowRight);
        Press(PhysicalKey.ArrowRight);
        Assert.Equal(290, Panel.Bounds.Width);
        Assert.Empty(_saved);
        Release(PhysicalKey.ArrowRight);
        Assert.Equal([290], _saved);

        Press(PhysicalKey.ArrowLeft);
        Release(PhysicalKey.ArrowLeft);
        Assert.Equal([290, 280], _saved);

        Hold(PhysicalKey.ArrowLeft);
        Assert.Equal(180, Panel.Bounds.Width);
        Hold(PhysicalKey.ArrowRight);
        Assert.Equal(480, Panel.Bounds.Width);
        Assert.Equal([290, 280, 180, 480], _saved);

        // At a limit nothing changes, so nothing is saved.
        Hold(PhysicalKey.ArrowRight);
        Assert.Equal(4, _saved.Count);
    }

    /// <summary>A small window shows less than the saved width, and a key must not save that.</summary>
    [AvaloniaFact]
    public void At_the_limit_of_the_window_the_saved_width_stays()
    {
        Panel.SetWidth(400);
        Window.Width = 500;
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        Assert.Equal(250, Panel.Bounds.Width);
        Edge.Focus(NavigationMethod.Tab);

        Hold(PhysicalKey.ArrowRight);

        Assert.Empty(_saved);
        Window.Width = 1000;
        Dispatcher.UIThread.RunJobs();
        Window.UpdateLayout();
        Assert.Equal(400, Panel.Bounds.Width);
    }

    [AvaloniaFact]
    public void A_key_that_is_down_when_the_focus_goes_saves_the_width_too()
    {
        Edge.Focus(NavigationMethod.Tab);
        Press(PhysicalKey.ArrowRight);

        _fixture.Choose(CommandId.OpenSavedHost);

        Assert.Equal([270], _saved);
    }

    [AvaloniaFact]
    public async Task The_mouse_leaves_the_focus_in_the_terminal()
    {
        await _fixture.Open();
        Assert.IsType<TerminalControl>(Focused);
        var place = Edge.TranslatePoint(new Point(2, 200), Window)!.Value;

        Window.MouseDown(place, MouseButton.Left);
        Window.MouseMove(place + new Vector(40, 0));
        Window.MouseUp(place + new Vector(40, 0), MouseButton.Left);

        Assert.IsType<TerminalControl>(Focused);
        Assert.Equal([300], _saved);
    }

    [AvaloniaFact]
    public void A_warning_stands_above_the_note_and_the_hosts()
    {
        var area = Panel.FindControl<LiveArea>("WarningArea")!;
        var note = Panel.FindControl<LiveArea>("NoteArea")!;
        Assert.False(area.IsOpen);
        var reader = new ScreenReader(Window);
        HostItem[] items = [new("a", HostItemKind.Host, "Main")];

        Panel.Show(new HostPanelContent(items, null, []) { Warning = "mock warning" });
        Window.UpdateLayout();

        Assert.True(area.IsOpen);
        Assert.Equal("mock warning", Panel.FindControl<TextBlock>("WarningText")!.Text);
        Assert.False(note.IsOpen);
        Assert.Equal(1, Panel.FindControl<ListBox>("List")!.ItemCount);

        Panel.Show(new HostPanelContent(items, "mock note", []));
        Window.UpdateLayout();
        Assert.False(area.IsOpen);
        Assert.True(note.IsOpen);
        Assert.Equal(["mock warning", "mock note"], reader.Said);
    }

    [AvaloniaFact]
    public void The_button_of_the_warning_is_reached_and_pressed_with_the_keyboard()
    {
        HostItem[] items = [new("a", HostItemKind.Host, "Main")];
        List<HostAction> chosen = [];
        Panel.Chosen += (_, action, _) =>
        {
            chosen.Add(action);
            Panel.Show(new HostPanelContent(items, null, []));
        };
        Panel.Show(new HostPanelContent(items, null, []) { Warning = "mock warning" });
        Window.UpdateLayout();
        var button = Panel.FindControl<Button>("CheckedButton")!;
        Assert.Equal("I Checked the Addresses", AutomationProperties.GetName(button));
        _fixture.Choose(CommandId.OpenSavedHost);

        Press(PhysicalKey.Tab);
        Assert.Same(button, Focused);
        Press(PhysicalKey.Space);
        Release(PhysicalKey.Space);

        Assert.Equal([HostAction.Checked], chosen);
        Assert.False(button.IsEffectivelyVisible);
        Assert.Same(Panel.FindControl<TextBox>("SearchBox"), Focused);
    }

    private void Drag(int by)
    {
        Edge.RaiseEvent(
            new VectorEventArgs { RoutedEvent = Thumb.DragDeltaEvent, Vector = new Vector(by, 0) }
        );
        Window.UpdateLayout();
    }

    private void Hold(PhysicalKey key)
    {
        for (var press = 0; press < 40; press++)
        {
            Press(key);
        }
        Release(key);
    }

    private void Press(PhysicalKey key) => Window.KeyPressQwerty(key, RawInputModifiers.None);

    private void Release(PhysicalKey key) => Window.KeyReleaseQwerty(key, RawInputModifiers.None);
}
