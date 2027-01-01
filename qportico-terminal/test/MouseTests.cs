using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class MouseTests : ContractTests
{
    private static readonly TerminalMouse _press = new(MouseAction.Press, MouseButton.Left, 2, 1);
    private static readonly TerminalMouse _release = _press with { Action = MouseAction.Release };
    private static readonly TerminalMouse _drag = _press with { Action = MouseAction.Move };
    private static readonly TerminalMouse _move = _drag with { Button = MouseButton.None };
    private static readonly TerminalMouse _wheel = new(MouseAction.WheelUp, MouseButton.None, 2, 1);

    private static string Send(TestTerminal terminal, params TerminalMouse[] events)
    {
        foreach (var mouse in events)
        {
            var sent = terminal.Emulator.Send(mouse);
            Assert.Equal(sent, terminal.TakeInput() is { Length: > 0 } input && Add(input));
        }
        return Take();
    }

    [ThreadStatic]
    private static string? _sent;

    private static bool Add(string input)
    {
        _sent += input + " ";
        return true;
    }

    private static string Take()
    {
        var sent = _sent ?? "";
        _sent = null;
        return sent.TrimEnd();
    }

    [Theory]
    [InlineData("\e[?9h", "\e[M #\"")]
    [InlineData("\e[?1000h", "\e[M #\" \e[M##\" \e[M`#\"")]
    [InlineData("\e[?1002h", "\e[M #\" \e[M@#\" \e[M##\" \e[M`#\"")]
    [InlineData("\e[?1003h", "\e[M #\" \e[M@#\" \e[M##\" \e[MC#\" \e[M`#\"")]
    [InlineData("\e[?1000;1006h", "\e[<0;3;2M \e[<0;3;2m \e[<64;3;2M")]
    [InlineData("\e[?1002;1006h", "\e[<0;3;2M \e[<32;3;2M \e[<0;3;2m \e[<64;3;2M")]
    [InlineData("\e[?1003;1006h", "\e[<0;3;2M \e[<32;3;2M \e[<0;3;2m \e[<35;3;2M \e[<64;3;2M")]
    [InlineData("\e[?1000h\e[?1000l", "")]
    public void Each_mode_sends_its_events(string output, string sent)
    {
        using var terminal = Create();
        terminal.Write(output);

        Assert.Equal(sent, Send(terminal, _press, _drag, _release, _move, _wheel));
        Assert.Equal("", terminal.TakeReplies());
    }

    [Fact]
    public void The_frame_tells_whether_the_program_takes_the_mouse()
    {
        using var terminal = Create();

        Assert.Equal(TerminalModes.Mouse, terminal.Write("\e[?1000h").Frame.Modes);
        Assert.Equal(TerminalModes.None, terminal.Write("\e[?1000l").Frame.Modes);
    }

    [Theory]
    [InlineData(MouseButton.Right, TerminalModifiers.None, "\e[<2;3;2M")]
    [InlineData(MouseButton.Middle, TerminalModifiers.Shift, "\e[<5;3;2M")]
    [InlineData(MouseButton.Left, TerminalModifiers.Alt | TerminalModifiers.Control, "\e[<24;3;2M")]
    public void Buttons_and_modifiers_are_sent(
        MouseButton button,
        TerminalModifiers modifiers,
        string sent
    )
    {
        using var terminal = Create();
        terminal.Write("\e[?1000;1006h");

        Assert.Equal(sent, Send(terminal, _press with { Button = button, Modifiers = modifiers }));
    }

    [Fact]
    public void The_oldest_mode_sends_no_modifiers()
    {
        using var terminal = Create();
        terminal.Write("\e[?9h");

        Assert.Equal("\e[M #\"", Send(terminal, _press with { Modifiers = TerminalModifiers.Alt }));
    }

    [Fact]
    public void A_press_without_a_button_is_not_sent()
    {
        using var terminal = Create();
        terminal.Write("\e[?1003;1006h");

        Assert.Equal("", Send(terminal, _press with { Button = MouseButton.None }));
        Assert.Equal("", Send(terminal, _release with { Button = MouseButton.None }));
    }

    [Fact]
    public void Pixel_reports_are_refused_so_cells_are_sent()
    {
        using var terminal = Create();
        terminal.Write("\e[?1000;1006h\e[?1016h\e[?1016$p");

        Assert.Equal("\e[<0;3;2M", Send(terminal, _press));
        Assert.Equal("\e[?1016;0$y", terminal.TakeReplies());
    }

    [Fact]
    public void A_position_outside_the_screen_is_moved_to_its_edge()
    {
        using var terminal = Create(columns: 20, rows: 5);
        terminal.Write("\e[?1000;1006h");

        Assert.Equal("\e[<0;20;5M", Send(terminal, _press with { Column = 99, Row = 99 }));
        Assert.Equal("\e[<0;1;1M", Send(terminal, _press with { Column = -1, Row = -1 }));
    }

    [Fact]
    public void Rows_of_the_scrollback_are_not_sent_and_the_others_count_from_the_live_screen()
    {
        using var terminal = Create(rows: 3);
        terminal.Write("1\r\n2\r\n3\r\n4\r\n5\e[?1000;1006h");
        terminal.Emulator.ScrollTo(1);

        Assert.Equal("", Send(terminal, _press with { Row = 0 }));
        Assert.Equal("\e[<0;3;1M", Send(terminal, _press with { Row = 1 }));
    }

    [Theory]
    [InlineData("\e[?1049h", "\e[A\e[A\e[A")]
    [InlineData("\e[?1049h\e[?1h", "\eOA\eOA\eOA")]
    [InlineData("\e[?1049h\e[?9h", "\e[A\e[A\e[A")]
    [InlineData("\e[?1049h\e[?1007l", "")]
    [InlineData("", "")]
    public void The_wheel_sends_arrows_on_the_second_screen(string output, string sent)
    {
        using var terminal = Create();
        terminal.Write(output);

        Assert.Equal(sent, Send(terminal, _wheel));
    }
}
