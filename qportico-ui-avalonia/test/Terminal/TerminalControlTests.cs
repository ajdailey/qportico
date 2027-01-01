using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using QPortico.Core.Terminal;
using MouseButton = Avalonia.Input.MouseButton;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>What the user does over a terminal, and what reaches the session.</summary>
public sealed class TerminalControlTests : IDisposable
{
    private readonly TerminalFixture _fixture = new();

    private RecordingInput Input => _fixture.Input;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task The_size_in_cells_follows_the_control_and_the_font()
    {
        var (font, size) = (_fixture.Font, Input.Size);
        Assert.InRange(size.Columns * font.Width, 640 - 8 - font.Width, 640 - 8);
        Assert.InRange(size.Rows * font.Height, 480 - 8 - font.Height, 480 - 8);

        _fixture.Window.Width = 320;
        await Wait.Until(() => Input.Size.Columns < size.Columns);
        Assert.InRange(Input.Size.Columns, (size.Columns / 2) - 1, size.Columns / 2);

        _fixture.Terminal.SetLook(TerminalFixture.Look with { FontPoints = 24 });
        Assert.InRange(Input.Size.Rows, (size.Rows / 2) - 1, (size.Rows / 2) + 1);
        Assert.Equal(_fixture.Font.Pixels, Input.Cell);
        Assert.NotEqual(font.Pixels, Input.Cell);
    }

    [AvaloniaFact]
    public void The_shaped_texts_go_with_the_font_and_with_the_window()
    {
        var frame = Frames
            .Of(_fixture.Input.Size, "e")
            .With(0, 0, cell => cell with { Text = "e\u0301" });
        _fixture.Paint(frame);
        var first = _fixture.Terminal.Painter!;
        Assert.Equal(1, first.Shaped);

        _fixture.Terminal.SetLook(TerminalFixture.Look with { FontPoints = 20 });
        _fixture.Paint(frame);
        var second = _fixture.Terminal.Painter!;

        Assert.Equal((0, 1), (first.Shaped, second.Shaped));
        _fixture.Window.Content = null;
        Assert.Equal(0, second.Shaped);
        Assert.Null(_fixture.Terminal.Painter);
        _fixture.Window.Content = _fixture.Terminal;
        _fixture.Paint(frame);
        Assert.Equal(1, _fixture.Terminal.Painter!.Shaped);
    }

    [AvaloniaFact]
    public void Painting_is_in_the_trail()
    {
        _fixture.Paint(Frames.Of(_fixture.Input.Size, "e"));

        Assert.Contains("paint-terminal", _fixture.Activity.Trail());
    }

    [AvaloniaFact]
    public void A_new_look_with_the_same_font_changes_no_size()
    {
        _fixture.Terminal.SetLook(TerminalFixture.Look with { Background = Frames.Red });

        Assert.Empty(Input.Calls);
    }

    [AvaloniaFact]
    public void Typed_text_and_keys_arrive_and_the_focus_stays()
    {
        var window = _fixture.Window;
        window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.None);
        window.KeyTextInput("a");
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.C, RawInputModifiers.Control);
        window.KeyTextInput("\u6587\u5b57");

        Assert.Equal(
            ["press a", "press Tab", "press Up", "press Character", "type \u6587\u5b57"],
            Input.Calls
        );
        Assert.True(_fixture.Terminal.IsFocused);
    }

    [AvaloniaFact]
    public void An_input_method_gets_the_place_of_the_cursor_and_shows_its_text_there()
    {
        var request = new TextInputMethodClientRequestedEventArgs
        {
            RoutedEvent = InputElement.TextInputMethodClientRequestedEvent,
        };
        _fixture.Terminal.RaiseEvent(request);
        var client = request.Client!;
        var moves = 0;
        client.CursorRectangleChanged += (_, _) => moves++;
        var frame = Frames.Of(Input.Size) with
        {
            Cursor = new TerminalCursor(5, 2, true, CursorShape.Bar, Frames.Red),
        };
        _fixture.Terminal.Show(frame);
        _fixture.Terminal.Show(frame);

        Assert.Equal(1, moves);
        Assert.True(client.CursorRectangle.Contains(_fixture.Cell(5, 2)));
        Assert.True(client.SupportsPreedit);
        client.SetPreeditText("HH");
        Assert.NotEmpty(_fixture.Paint(frame).Ink(6, 2, Frames.Paper));
        client.SetPreeditText(null);
        Assert.Empty(_fixture.Paint(frame).Ink(6, 2, Frames.Paper));
    }

    [AvaloniaFact]
    public void A_drag_selects_and_a_click_only_clears()
    {
        var window = _fixture.Window;
        window.MouseDown(_fixture.Cell(2, 1), MouseButton.Left);
        window.MouseMove(_fixture.Cell(2, 1) + new Point(1, 1));
        window.MouseMove(_fixture.Cell(4, 1));
        window.MouseMove(_fixture.Cell(6, 3));
        window.MouseUp(_fixture.Cell(6, 3), MouseButton.Left);
        window.MouseMove(_fixture.Cell(8, 3));
        Assert.Equal(
            ["select 2,1 Character", "extend 4,1 0", "extend 6,3 0", "selected"],
            Input.Taken()
        );

        _fixture.Terminal.Show(Frames.Of(Input.Size) with { HasSelection = true });
        Click(20, 9);

        Assert.Equal(["clear"], Input.Calls);
    }

    [AvaloniaFact]
    public void Shift_with_a_click_extends_a_selection()
    {
        _fixture.Terminal.Show(Frames.Of(Input.Size) with { HasSelection = true });

        Click(7, 2, RawInputModifiers.Shift);

        Assert.Equal(["extend 7,2 0", "selected"], Input.Calls);
    }

    [AvaloniaFact]
    public void A_double_click_selects_a_word_and_a_third_the_line()
    {
        _fixture.Window.Click(_fixture.Cell(3, 0), count: 3);

        Assert.Equal(["select 3,0 Word", "selected", "select 3,0 Line", "selected"], Input.Calls);
    }

    [AvaloniaTheory]
    [InlineData(500, "select 3,0 Word,selected")]
    [InlineData(501, "")]
    public void The_time_between_the_clicks_makes_a_double_click(uint apart, string expected)
    {
        _fixture.Window.Click(_fixture.Cell(3, 0), count: 2, apart);

        Assert.Equal(expected, string.Join(',', Input.Calls));
    }

    [AvaloniaFact]
    public async Task A_drag_past_the_edge_keeps_scrolling_until_the_button_goes_up()
    {
        _fixture.Terminal.Show(Frames.Of(Input.Size));
        var window = _fixture.Window;
        window.MouseDown(_fixture.Cell(2, 1), MouseButton.Left);
        window.MouseMove(new Point(40, -20));

        await Wait.Until(() =>
            Input.Calls.Count(call => call.EndsWith(",0 2", StringComparison.Ordinal)) >= 2
        );

        window.MouseUp(new Point(40, -20), MouseButton.Left);
        Input.Calls.Clear();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(5);
        Assert.Empty(Input.Calls);
    }

    [AvaloniaFact]
    public void A_program_that_asked_for_the_mouse_gets_it()
    {
        _fixture.Terminal.Show(Frames.Of(Input.Size) with { Modes = TerminalModes.Mouse });
        var window = _fixture.Window;
        window.MouseDown(_fixture.Cell(2, 1), MouseButton.Right);
        window.MouseMove(_fixture.Cell(3, 1));
        window.MouseMove(_fixture.Cell(3, 1) + new Point(1, 1));
        window.MouseUp(_fixture.Cell(3, 1), MouseButton.Right);
        window.MouseMove(_fixture.Cell(4, 1));
        Assert.Equal(
            [
                "mouse Press Right 2,1",
                "mouse Move Right 3,1",
                "mouse Release Right 3,1",
                "mouse Move None 4,1",
            ],
            Input.Taken()
        );

        window.MouseDown(_fixture.Cell(2, 1), MouseButton.Left, RawInputModifiers.Shift);
        window.MouseMove(_fixture.Cell(5, 1), RawInputModifiers.Shift);
        window.MouseUp(_fixture.Cell(5, 1), MouseButton.Left, RawInputModifiers.Shift);
        Assert.Equal(["select 2,1 Character", "extend 5,1 0", "selected"], Input.Calls);
    }

    [AvaloniaTheory]
    [InlineData(false, false, "middle click")]
    [InlineData(true, false, "mouse Press Middle 2,1,mouse Release Middle 2,1")]
    [InlineData(true, true, "middle click")]
    public void A_middle_click_is_for_the_program_only_when_it_asked(
        bool asked,
        bool shift,
        string expected
    )
    {
        var modes = asked ? TerminalModes.Mouse : TerminalModes.None;
        _fixture.Terminal.Show(Frames.Of(Input.Size) with { Modes = modes });
        var held = shift ? RawInputModifiers.Shift : RawInputModifiers.None;

        _fixture.Window.MouseDown(_fixture.Cell(2, 1), MouseButton.Middle, held);
        _fixture.Window.MouseUp(_fixture.Cell(2, 1), MouseButton.Middle, held);

        Assert.Equal(
            expected,
            string.Join(
                ',',
                Input.Calls.Where(call => !call.StartsWith("focus", StringComparison.Ordinal))
            )
        );
    }

    [AvaloniaFact]
    public void The_wheel_scrolls_in_whole_steps_and_zooms_with_Ctrl()
    {
        var window = _fixture.Window;
        var cell = _fixture.Cell(1, 1);
        window.MouseWheel(cell, new Vector(0, 1));
        window.MouseWheel(cell, new Vector(0, -0.5));
        window.MouseWheel(cell, new Vector(0, -0.5));
        window.MouseWheel(cell, new Vector(0, 1), RawInputModifiers.Shift);
        Assert.Equal(
            ["wheel WheelUp 1,1", "wheel WheelDown 1,1", "scroll WheelUp 1,1"],
            Input.Taken()
        );

        _fixture.Terminal.Show(Frames.Of(Input.Size) with { Modes = TerminalModes.Mouse });
        window.MouseWheel(cell, new Vector(0, 2), RawInputModifiers.Control);

        Assert.Equal(["zoom 2"], Input.Calls);
    }

    [AvaloniaFact]
    public void A_screen_reader_gets_the_visible_text()
    {
        var peer = ControlAutomationPeer.CreatePeerForElement(_fixture.Terminal);
        var changes = new List<object?>();
        peer.PropertyChanged += (_, change) => changes.Add(change.NewValue);

        _fixture.Terminal.Show(Frames.Of(Input.Size, "ls  -l", "", "\u6587|x"));
        _fixture.Terminal.Show(Frames.Of(Input.Size, "ls  -l", "", "\u6587|x"));

        Assert.Equal("ls  -l\n\n\u6587x", Assert.IsAssignableFrom<IValueProvider>(peer).Value);
        Assert.Equal(["ls  -l\n\n\u6587x"], changes);
        Assert.Equal(AutomationControlType.Document, peer.GetAutomationControlType());
        Assert.True(peer.IsKeyboardFocusable());
    }

    private void Click(int column, int row, RawInputModifiers held = RawInputModifiers.None)
    {
        _fixture.Window.MouseDown(_fixture.Cell(column, row), MouseButton.Left, held);
        _fixture.Window.MouseUp(_fixture.Cell(column, row), MouseButton.Left, held);
    }
}
