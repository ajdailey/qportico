using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What the modes start with, what the resets change and what is saved.</summary>
public sealed class ModeSetTests
{
    /// <summary>Each mode with a value of its own: number, value at the start, after DECSTR.</summary>
    public static readonly TheoryData<string, bool, bool> Modes = new()
    {
        { "4", false, false },
        { "20", false, true },
        { "?1", false, false },
        { "?5", false, true },
        { "?6", false, false },
        { "?7", true, true },
        { "?9", false, true },
        { "?12", false, false },
        { "?25", true, true },
        { "?66", false, false },
        { "?69", false, false },
        { "?80", false, true },
        { "?1000", false, true },
        { "?1002", false, true },
        { "?1003", false, true },
        { "?1004", false, true },
        { "?1006", false, true },
        { "?1007", true, false },
        { "?2004", false, true },
        { "?2026", false, false },
        { "?2031", false, false },
        { "?8452", false, true },
    };

    /// <summary>The column after DECSTR is the value after a change and the reset.</summary>
    [Theory]
    [MemberData(nameof(Modes))]
    public void A_mode_is_set_reported_and_reset(string mode, bool initial, bool afterSoft)
    {
        var screen = new TestScreen();
        Assert.Equal(initial, IsSet(screen, mode));

        screen.Write($"\e[{mode}{(initial ? 'l' : 'h')}");
        Assert.Equal(!initial, IsSet(screen, mode));
        Assert.Equal(afterSoft, IsSet(screen.Write("\e[!p"), mode));

        screen.Write($"\e[{mode}{(initial ? 'l' : 'h')}\ec");
        Assert.Equal(initial, IsSet(screen, mode));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void A_saved_mode_comes_back_each_time(string mode, bool initial, bool afterSoft)
    {
        _ = afterSoft;
        if (mode[0] != '?')
        {
            return;
        }
        var other = initial ? 'l' : 'h';
        var screen = new TestScreen().Write(
            $"\e[{mode}{other}\e[{mode}s\e[{mode}{(initial ? 'h' : 'l')}"
        );
        Assert.Equal(initial, IsSet(screen, mode));

        Assert.Equal(!initial, IsSet(screen.Write($"\e[{mode}r"), mode));
        Assert.Equal(!initial, IsSet(screen.Write($"\ec\e[{mode}r"), mode));
    }

    /// <summary>A program that asks sees the modes of pictures only while they are on.</summary>
    [Fact]
    public void The_modes_of_pictures_are_unknown_without_them()
    {
        const string Asks = "\e[?80$p\e[?1070$p\e[?8452$p";
        var screen = new TestScreen().Write("\e[?80h\e[?1070l" + Asks);
        Assert.Equal("\e[?80;1$y\e[?1070;3$y\e[?8452;2$y", screen.TakeReplies());

        screen.Interpreter.SetPictures(false);
        Assert.Equal("\e[?80;0$y\e[?1070;0$y\e[?8452;0$y", screen.Write(Asks).TakeReplies());

        // A full reset does not change the setting of the user.
        Assert.Equal(
            "\e[?80;0$y\e[?1070;0$y\e[?8452;0$y",
            screen.Write("\ec" + Asks).TakeReplies()
        );
        screen.Interpreter.SetPictures(true);
        Assert.Equal("\e[?80;2$y\e[?1070;3$y\e[?8452;2$y", screen.Write(Asks).TakeReplies());
    }

    [Theory]
    [InlineData("", CursorShape.Block, false)]
    [InlineData("\e[ q", CursorShape.Block, true)]
    [InlineData("\e[0 q", CursorShape.Block, true)]
    [InlineData("\e[1 q", CursorShape.Block, true)]
    [InlineData("\e[2 q", CursorShape.Block, false)]
    [InlineData("\e[3 q", CursorShape.Underline, true)]
    [InlineData("\e[4 q", CursorShape.Underline, false)]
    [InlineData("\e[5 q", CursorShape.Bar, true)]
    [InlineData("\e[6 q", CursorShape.Bar, false)]
    [InlineData("\e[5 q\e[7 q", CursorShape.Bar, true)]
    [InlineData("\e[5 q\e[?12l", CursorShape.Bar, false)]
    [InlineData("\e[6 q\e[?12h", CursorShape.Bar, true)]
    [InlineData("\e[5 q\e[!p", CursorShape.Block, false)]
    [InlineData("\e[5 q\ec", CursorShape.Block, false)]
    public void The_cursor_has_a_shape_and_blinks(string output, CursorShape shape, bool blinks)
    {
        var modes = new TestScreen().Write(output).Modes;

        Assert.Equal((shape, blinks), (modes.Shape, modes[Mode.CursorBlinks]));
    }

    [Theory]
    [InlineData("\e=", true)]
    [InlineData("\e=\e>", false)]
    [InlineData("\e[?66h", true)]
    [InlineData("\e[?66h\e>", false)]
    public void The_keypad_mode_has_two_forms(string output, bool application) =>
        Assert.Equal(application, new TestScreen().Write(output).Modes[Mode.ApplicationKeypad]);

    /// <summary>The values are the numbers that TE2d gives the mouse encoder.</summary>
    [Fact]
    public void One_mouse_mode_replaces_another()
    {
        var screen = new TestScreen().Write("\e[?1000h\e[?1003h");
        Assert.Equal(MouseTracking.Any, screen.Modes.Mouse);

        Assert.Equal(MouseTracking.Press, screen.Write("\e[?9h").Modes.Mouse);
        Assert.Equal(MouseTracking.None, screen.Write("\e[?1002l").Modes.Mouse);
    }

    [Fact]
    public void Clearing_the_alternate_screen_counts_as_work()
    {
        var screen = new TestScreen(10, 100);

        screen.WriteOnce("\e[?1049;1049;1049h\ec"u8);

        Assert.Equal((3 + 2) * 100 * WorkBudget.Row, screen.Budget.Done);
    }

    /// <summary>As in xterm. The slot of the main screen, which <c>?1049l</c> restores, stays.</summary>
    [Fact]
    public void Entering_the_alternate_screen_again_saves_the_cursor_there()
    {
        var screen = new TestScreen().Write("\e[?1049h\e[2;3H\e7\e[4;5H\e[?1049h\e8");
        Assert.Equal((4, 5), screen.Cursor);
        Assert.Equal((1, 1), screen.Write("\e[?1049l").Cursor);
    }

    private static bool IsSet(TestScreen screen, string mode)
    {
        var reply = screen.Write($"\e[{mode}$p").TakeReplies();
        Assert.Contains(reply, new[] { $"\e[{mode};1$y", $"\e[{mode};2$y" });
        return reply.EndsWith("1$y", StringComparison.Ordinal);
    }
}
