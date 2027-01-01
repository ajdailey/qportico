namespace QPortico.Terminal.Tests;

public sealed class UpdateTests : ContractTests
{
    private const string Start = "\e[?2026h";
    private const string End = "\e[?2026l";

    [Fact]
    public void An_update_lasts_from_its_start_to_its_end()
    {
        using var terminal = Create(rows: 1);
        Assert.False(terminal.Emulator.Updating);

        terminal.Write($"{Start}half");
        Assert.True(terminal.Emulator.Updating);
        Assert.Equal("half", terminal.Screen());

        terminal.Write($" whole{End}");
        Assert.False(terminal.Emulator.Updating);
        Assert.Equal("half whole", terminal.Screen());
    }

    [Fact]
    public void A_start_and_an_end_can_be_cut_between_two_writes()
    {
        using var terminal = Create();

        terminal.Write(Start[..5]);
        Assert.False(terminal.Emulator.Updating);
        terminal.Write(Start[5..]);
        Assert.True(terminal.Emulator.Updating);

        terminal.Write(End[..^1]);
        Assert.True(terminal.Emulator.Updating);
        terminal.Write(End[^1..]);
        Assert.False(terminal.Emulator.Updating);
    }

    [Fact]
    public void One_end_ends_many_starts()
    {
        using var terminal = Create();

        terminal.Write(string.Concat(Enumerable.Repeat(Start, 10_000)));
        Assert.True(terminal.Emulator.Updating);

        Assert.False(terminal.Write(End).Emulator.Updating);
    }

    [Theory]
    [InlineData("\ec")]
    [InlineData("\e[!p")]
    [InlineData("\e[?25;2026l")]
    public void A_reset_ends_an_update(string output)
    {
        using var terminal = Create();

        terminal.Write(Start + output + "\e[?2026$p");

        Assert.False(terminal.Emulator.Updating);
        Assert.Equal("\e[?2026;2$y", terminal.TakeReplies());
    }

    [Fact]
    public void The_caller_ends_an_update_also_inside_a_sequence()
    {
        using var terminal = Create(rows: 1);
        terminal.Write($"{Start}\e[3");

        terminal.Emulator.EndUpdate();
        terminal.Write("1mx\e[?2026$p");

        Assert.False(terminal.Emulator.Updating);
        Assert.Equal("x", terminal.Screen());
        Assert.Equal(TestTerminal.Colors.Palette[1], terminal.Cell(0, 0).Foreground);
        Assert.Equal("\e[?2026;2$y", terminal.TakeReplies());
        Assert.True(terminal.Write(Start).Emulator.Updating);
    }

    [Fact]
    public void The_mode_query_answers_the_state()
    {
        using var terminal = Create();

        terminal.Write($"\e[?2026$p{Start}\e[?2026$p{End}\e[?2026$p");

        Assert.Equal("\e[?2026;2$y\e[?2026;1$y\e[?2026;2$y", terminal.TakeReplies());
    }

    [Fact]
    public void Modes_in_the_same_sequence_are_set_too()
    {
        using var terminal = Create();

        terminal.Write("\e[?25l\e[?2026;25h");

        Assert.True(terminal.Emulator.Updating);
        Assert.True(terminal.Frame.Cursor.Visible);
    }
}
