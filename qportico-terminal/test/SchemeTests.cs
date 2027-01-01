using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

/// <summary>What a program learns about a light or dark background, without a color.</summary>
public sealed class SchemeTests : ContractTests
{
    private const string Dark = "\e[?997;1n";
    private const string Light = "\e[?997;2n";

    [Theory]
    [InlineData(0x000000, Dark)]
    [InlineData(0x1B2E44, Dark)]
    [InlineData(0x757575, Dark)]
    [InlineData(0x767676, Light)]
    [InlineData(0xFFFFFF, Light)]
    // Equal parts of red, green and blue differ in luminance.
    [InlineData(0xFF0000, Light)]
    [InlineData(0x00FF00, Light)]
    [InlineData(0x0000FF, Dark)]
    public void A_query_tells_the_user_s_background(int background, string answer)
    {
        using var terminal = Create();
        terminal.Emulator.SetColors(With(background));

        foreach (var screen in new[] { "", "\e[?1049h" })
        {
            Assert.Equal(answer, terminal.Write(screen + "\e[?996n").TakeReplies());
        }
    }

    [Fact]
    public void Each_query_gets_one_answer()
    {
        using var terminal = Create();

        terminal.Write("\e[?2031h\e[?996n\e[?996;996n");

        Assert.Equal(Dark + Dark, terminal.TakeReplies());
        Assert.Equal(2, terminal.ReplyCount);
    }

    /// <summary>Else a file that is shown could choose the answer.</summary>
    [Theory]
    [InlineData("\e]11;#ffffff\a")]
    [InlineData("\e]4;0;#ffffff\a")]
    [InlineData("\e[?5h")]
    public void The_colors_of_a_program_change_nothing(string output)
    {
        using var terminal = Create();

        terminal.Write("\e[?2031h" + output + "\e[?996n");
        Assert.Equal(Dark, terminal.TakeReplies());

        terminal.Emulator.SetColors(TestTerminal.Colors);
        Assert.Equal("", terminal.TakeReplies());
        terminal.Write(output);
        terminal.Emulator.SetColors(With(0xFFFFFF));
        Assert.Equal(Light, terminal.TakeReplies());
    }

    [Fact]
    public void A_change_between_light_and_dark_is_reported_once()
    {
        using var terminal = Create();
        terminal.Emulator.SetColors(With(0xFFFFFF));
        Assert.Equal("", terminal.Write("\e[?2031h").TakeReplies());

        string[] expected = ["", Dark, "", Light, "", Dark];
        int[] backgrounds = [0xFFFFDD, 0x000000, 0x002B36, 0xFFFFFF, 0xFFFFFF, 0x000000];
        foreach (var (background, report) in backgrounds.Zip(expected))
        {
            terminal.Emulator.SetColors(With(background));
            Assert.Equal(report, terminal.TakeReplies());
        }
        Assert.Equal("", terminal.TakeInput());
    }

    [Theory]
    [InlineData("")]
    [InlineData("\e[?2031h\e[?2031l")]
    [InlineData("\e[?2031h\e[!p")]
    [InlineData("\e[?2031h\ec")]
    [InlineData("\e[2031h")]
    public void Without_the_mode_a_change_is_not_reported(string output)
    {
        using var terminal = Create();

        terminal.Write(output).Emulator.SetColors(With(0xFFFFFF));

        Assert.Equal("", terminal.TakeReplies());
        Assert.Equal(Light, terminal.Write("\e[?996n").TakeReplies());
    }

    [Fact]
    public void Refused_colors_report_nothing()
    {
        using var terminal = Create();
        terminal.Write("\e[?2031h");

        Assert.Throws<ArgumentException>(() =>
            terminal.Emulator.SetColors(With(0xFFFFFF) with { Palette = [] })
        );

        Assert.Equal(Dark, terminal.Write("\e[?996n").TakeReplies());
    }

    private static TerminalColors With(int background) =>
        TestTerminal.Colors with
        {
            Background = new Rgb(background),
        };
}
