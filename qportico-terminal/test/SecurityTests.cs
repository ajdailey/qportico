using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

public sealed class SecurityTests : ContractTests
{
    /// <summary>The requests that no version of the terminal answers.</summary>
    public static readonly TheoryData<string> Refused =
    [
        "\e]52;c;?\a",
        "\e]52;c;c2VjcmV0\a\e]52;c;?\a",
        "\e]5522;type=read;Lg==\e\\",
        "\e[?5522h\e[?5522l",
        "\e[1;1;1;1;1;1*y",
        "\e[21t",
        "\e[20t",
        "\e]2;evil\a\e[21t\e[20t",
        "\e[11t\e[13t\e[14;2t\e[15t\e[19t",
        "\u0005",
        "\e[>q",
        "\e]99;i=1:p=?;\e\\",
        "\e]22;?\e\\",
        "\e]1337;ReportCellSize\a",
        "\e]50;?\a",
        "\e_Gi=31,s=1,v=1,a=q,t=d,f=24;AAAA\e\\",
        "\eP+q544e\e\\",
        "\eP+q0d726d202d72660d\e\\",
        "\e[?2048h",
    ];

    /// <summary>
    /// Every request here is one a program must not get an answer to. The position report at the end
    /// shows that the terminal took all of it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Refused))]
    public void A_request_for_more_than_the_terminal_gives_is_not_answered(string output)
    {
        using var terminal = Create();

        terminal.Write(output + "\e[1;1H\e[6n");
        terminal.Emulator.Resize(new TerminalSize(21, 6));

        Assert.Equal("\e[1;1R", terminal.TakeReplies());
        Assert.Equal("", terminal.TakeInput());
        Assert.Equal("|||||", terminal.Screen());
    }

    [Theory]
    [InlineData("\e[8;50;50t")]
    [InlineData("\e[4;500;500t")]
    [InlineData("\e[9;1t")]
    [InlineData("\e[24t")]
    [InlineData("\e[134217727t")]
    [InlineData("\e[50*|")]
    [InlineData("\e[132$|")]
    [InlineData("\e[?40h\e[?3h")]
    public void The_program_cannot_change_the_size(string output)
    {
        using var terminal = Create();

        terminal.Write(output + "\e[18t");

        Assert.Equal(new TerminalSize(20, 5), terminal.Emulator.Size);
        Assert.Equal(new TerminalSize(20, 5), terminal.Frame.Size);
        Assert.Equal("\e[8;5;20t", terminal.TakeReplies());
    }

    [Theory]
    [InlineData("\ePq#0;2;0;0;0#0~~@@vv@@~~$-\e\\")]
    [InlineData("\e_Ga=T,f=24,s=1,v=1;AAAA\e\\")]
    [InlineData("\e]1337;File=inline=1:AAAA\a")]
    [InlineData("\e]8;;http://example.invalid/\e\\")]
    [InlineData("\e]66;s=2;big\a")]
    [InlineData("\e]9;note\a\e]777;notify;a;b\a\e]133;A\a\e]7;file:///x\a\e]1;icon\a")]
    [InlineData("\eXtext\e\\\e^text\e\\\e_text\e\\")]
    public void Images_links_and_other_strings_leave_no_trace(string output)
    {
        using var terminal = Create();

        terminal.Write(output + "x");

        Assert.Equal("x||||", terminal.Screen());
        Assert.Equal((1, 0), (terminal.Frame.Cursor.Column, terminal.Frame.Cursor.Row));
        Assert.Empty(terminal.Titles);
        Assert.Equal(0, terminal.Bells);
    }

    [Theory]
    [InlineData("\e[c")]
    [InlineData("\e[>c")]
    [InlineData("\e[5n")]
    [InlineData("\e[?2004$p")]
    [InlineData("\eP$qm\e\\")]
    public void Common_queries_are_answered(string output)
    {
        using var terminal = Create();

        Assert.StartsWith("\e", terminal.Write(output).TakeReplies(), StringComparison.Ordinal);
        Assert.Equal("", terminal.TakeInput());
    }

    [Fact]
    public void A_missing_mode_is_dropped_from_a_list_and_the_others_are_set()
    {
        using var terminal = Create();

        terminal.Write("\e[?2026;25;3l\e[?3;1049;9001h");

        Assert.False(terminal.Frame.Cursor.Visible);
        Assert.Equal(TerminalModes.AlternateScreen, terminal.Frame.Modes);
    }

    [Fact]
    public void The_program_cannot_write_to_a_status_line()
    {
        using var terminal = Create();

        terminal.Write("\e[2$~\e[1$}text");

        Assert.Equal("text||||", terminal.Screen());
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a\tb\u0001\u007F\u0085c", "abc")]
    [InlineData("exe\u202Etxt\u2066\u200F\u061C\u2028", "exetxt")]
    [InlineData("漢字 \U0001F468\u200D\U0001F469", "漢字 \U0001F468\u200D\U0001F469")]
    [InlineData("a;b", "a;b")]
    public void A_title_has_no_control_or_direction_characters(string sent, string title)
    {
        using var terminal = Create();

        terminal.Write($"\e]0;{sent}\a");

        Assert.Equal([title], terminal.Titles);
    }

    [Fact]
    public void A_long_title_is_cut_between_characters()
    {
        using var terminal = Create();

        var title = string.Concat(Enumerable.Repeat("\U0001F600", 2000));
        terminal.Write($"\e]2;x{title}\a");

        var cut = Assert.Single(terminal.Titles);
        Assert.Equal(255, cut.Length);
        Assert.True(char.IsLowSurrogate(cut[^1]));
    }

    [Fact]
    public void Saved_titles_are_restored_and_limited()
    {
        using var terminal = Create();
        for (var i = 1; i <= 1000; i++)
        {
            terminal.Write($"\e]2;{i}\a\e[22;0t");
        }
        terminal.Titles.Clear();

        for (var i = 0; i < 1000; i++)
        {
            terminal.Write("\e[23;0t");
        }

        Assert.Equal(
            ["999", "998", "997", "996", "995", "994", "993", "992", "991"],
            terminal.Titles
        );
    }

    [Fact]
    public void A_control_sequence_past_the_limit_is_ignored_whole()
    {
        using var terminal = Create();

        terminal.Write($"\e[{new string(';', 2000)}31mx\e[{new string('0', 900)}31my");

        Assert.Equal("xy||||", terminal.Screen());
        Assert.Equal(TestTerminal.Colors.Foreground, terminal.Cell(0, 0).Foreground);
        Assert.Equal(new Rgb(0x111111), terminal.Cell(1, 0).Foreground);
    }

    [Theory]
    [InlineData("I")]
    [InlineData("Z")]
    [InlineData("b")]
    [InlineData("@")]
    [InlineData("P")]
    [InlineData("X")]
    [InlineData("L")]
    [InlineData("M")]
    [InlineData("S")]
    [InlineData("T")]
    [InlineData("A")]
    [InlineData("B")]
    [InlineData("C")]
    [InlineData("D")]
    [InlineData("E")]
    [InlineData("F")]
    [InlineData("G")]
    [InlineData("d")]
    [InlineData("'}")]
    [InlineData("'~")]
    [InlineData(" @")]
    [InlineData(" A")]
    public void Huge_counts_take_no_longer_than_the_screen_is_large(string final)
    {
        using var terminal = Create(columns: 200, rows: 60);
        var output = string.Concat(Enumerable.Repeat($"x\e[2147483647{final}", 200));

        // A loop over such a count would take minutes here.
        terminal.Write(output);

        Assert.Equal("x", terminal.Write("\ecx").Cell(0, 0).Text);
    }

    [Theory]
    [InlineData(0xD800)]
    [InlineData(0xDFFF)]
    [InlineData(0x110000)]
    [InlineData(int.MaxValue)]
    public void Filling_with_something_that_is_not_a_character_does_nothing(int character)
    {
        using var terminal = Create();

        terminal.Write($"\e[{character};1;1;2;2$xok");

        Assert.Equal("ok||||", terminal.Screen());
    }

    [Fact]
    public void A_character_has_a_limited_number_of_marks()
    {
        using var terminal = Create();

        terminal.Write("a" + new string('\u0301', 1000) + "b");

        Assert.Equal(17, terminal.Cell(0, 0).Text!.Length);
        Assert.Equal("b", terminal.Cell(1, 0).Text);
    }

    [Fact]
    public void Repeating_a_character_fills_at_most_one_row()
    {
        using var terminal = Create(columns: 5, rows: 3);

        terminal.Write("x\e[1000b");

        Assert.Equal("xxxxx|x|", terminal.Screen());
    }
}
