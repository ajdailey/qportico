using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// The form with one byte per number, and that each mode sends only what the program asked for.
/// </summary>
public sealed class MouseEncoderTests
{
    private static readonly TerminalMouse _press = new(MouseAction.Press, MouseButton.Left, 0, 0);

    private static byte[] Encode(TerminalMouse mouse, int column, int row, bool sgr = false) =>
        MouseEncoder.Encode(mouse, column, row, MouseTracking.Any, sgr);

    [Theory]
    [InlineData(94, 0, 127, 33)]
    [InlineData(95, 0, 128, 33)]
    [InlineData(222, 222, 255, 255)]
    public void A_position_is_one_byte_for_each_number(int column, int row, byte x, byte y) =>
        Assert.Equal([0x1B, (byte)'[', (byte)'M', 32, x, y], Encode(_press, column, row));

    [Theory]
    [InlineData(223, 0)]
    [InlineData(0, 223)]
    [InlineData(999, 999)]
    public void A_position_that_does_not_fit_a_byte_is_not_sent(int column, int row)
    {
        Assert.Empty(Encode(_press, column, row));
        Assert.Empty(Encode(_press with { Action = MouseAction.Move }, column, row));
        Assert.Empty(Encode(_press with { Action = MouseAction.WheelUp }, column, row));
        Assert.NotEmpty(Encode(_press, column, row, sgr: true));
    }

    /// <summary>Without it, the program would drag on after the button is up.</summary>
    [Fact]
    public void A_release_that_does_not_fit_is_sent_at_the_last_position() =>
        Assert.Equal(
            [0x1B, (byte)'[', (byte)'M', 35, 255, 34],
            Encode(_press with { Action = MouseAction.Release }, 999, 1)
        );

    [Fact]
    public void A_program_that_asked_for_nothing_gets_nothing()
    {
        foreach (var action in Enum.GetValues<MouseAction>())
        {
            foreach (var button in Enum.GetValues<MouseButton>())
            {
                var mouse = new TerminalMouse(action, button, 0, 0);
                Assert.Empty(MouseEncoder.Encode(mouse, 0, 0, MouseTracking.None, sgr: true));
                Assert.Equal(
                    action == MouseAction.Press && button != MouseButton.None,
                    MouseEncoder.Encode(mouse, 0, 0, MouseTracking.Press, sgr: true).Length > 0
                );
            }
        }
    }

    [Fact]
    public void The_wheel_down_has_its_own_code() =>
        Assert.Equal(
            "\e[<65;1;1M"u8.ToArray(),
            Encode(_press with { Action = MouseAction.WheelDown }, 0, 0, sgr: true)
        );
}
