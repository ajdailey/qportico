using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Resets, the two screens and the current link.</summary>
public sealed class ScreenTests
{
    private const string Changed =
        "\e[?69h\e[2;5s\e[2;3r\e[?6h\e[?7l\e[4h\e(0\e[1;41m\eN\e[2;3H\eH\e7";

    [Fact]
    public void A_full_reset_gives_the_state_after_creation()
    {
        var screen = new TestScreen(10, 4).Write(
            $"text\e[?47hother\e[?47l{Changed}abc\e[3g\e[?47h{Changed}\ec"
        );

        Assert.True(screen.Shows(new TestScreen(10, 4).Write("\e[?47h\e[?47l")));
        Assert.Equal("        x", screen.Write("\tx").Text.Split('|')[0]);
    }

    [Fact]
    public void A_soft_reset_keeps_text_position_and_tab_stops()
    {
        var screen = new TestScreen(10, 4).Write($"text{Changed}\e[!p");

        Assert.Equal(("text|||", (3, 4)), (screen.Text, screen.Cursor));
        // The saved cursor is gone, and x and y are plain, in one row and not inserted.
        screen.Write("\rq\t\e[1;1Hy\e8z");
        Assert.Equal("zext||q|", screen.Text);
        Assert.Equal("..........", screen.Colors(0).Replace('*', '.'));
        Assert.Equal((0, 0), (screen.Screen.Margins.Left, screen.Screen.Margins.Top));
        Assert.Equal(3, screen.Write("\e[3;1H\t").Screen.Column);
    }

    [Fact]
    public void Each_screen_has_its_own_text_and_saved_cursor()
    {
        var screen = new TestScreen(10, 2).Write("main\e7\e[?47h");
        Assert.Equal(("|", (1, 5)), (screen.Text, screen.Cursor));

        screen.Write("\e[2;2Halt\e7\e[?47l");
        Assert.Equal("main|", screen.Text);
        Assert.Equal((1, 5), screen.Write("\e8").Cursor);

        Assert.Equal((" alt", (2, 5)), (screen.Write("\e[?47h\e8").Text[1..], screen.Cursor));
    }

    /// <summary>The link belongs to the text, not to the saved cursor or to blank cells.</summary>
    [Fact]
    public void Restoring_the_cursor_keeps_the_link_and_erased_cells_have_none()
    {
        var screen = new TestScreen(10, 2).Write("\e[1;41m\e7");
        screen.Screen.Style = screen.Screen.Style with { Link = 5 };

        screen.Write("\e8ab\e[1;1H\e[X");

        var row = screen.Screen.Rows[0];
        Assert.Equal(5u, screen.Screen.Style.Link);
        Assert.Equal(5u, row.StyleAt(1).Link);
        Assert.Equal(new CellStyle(0, 1 << 24 | 1, 0, 0), row.StyleAt(0));
    }
}
