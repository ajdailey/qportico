using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What only the own engine offers through the contract, and its limits.</summary>
public sealed class EngineEmulatorTests
{
    private const string Header = "**\u0018B0100000023be50\r";

    private static TestTerminal Create(int columns = 20, int rows = 5, int scrollback = 100) =>
        new(columns, rows, scrollback);

    [Fact]
    public void A_string_without_an_end_hides_the_output_until_the_caller_ends_it()
    {
        using var terminal = Create(rows: 1);

        terminal.Write("a\e]2;hidden");
        Assert.Equal(("a", 8), (terminal.Screen(), terminal.Emulator.HiddenBytes));

        terminal.Emulator.ShowOutput();
        Assert.Equal(0, terminal.Emulator.HiddenBytes);
        Assert.Equal("ab", terminal.Write("b").Screen());
        Assert.Empty(terminal.Titles);
    }

    [Fact]
    public void A_copy_request_is_reported_and_nothing_is_sent()
    {
        using var terminal = Create();

        // An override of the direction before "text".
        terminal.Write("\e]52;c;4oCudGV4dA==\a\e]52;c;?\a");

        var request = Assert.Single(terminal.Copies);
        Assert.Equal(("\u202Etext", "\uFFFDtext"), (request.TextToCopy, request.TextToShow));
        Assert.Equal(("", ""), (terminal.TakeInput(), terminal.TakeReplies()));
    }

    [Fact]
    public void A_transfer_ends_the_write_after_its_header()
    {
        using var terminal = Create();
        var output = Encoding.ASCII.GetBytes($"x{Header}next");

        Assert.Equal(output.Length - "next".Length, terminal.Emulator.Write(output));

        Assert.Equal([TransferDirection.ToHost], terminal.Transfers);
    }

    /// <summary>The caller can cancel between two writes, so one must end at the limit.</summary>
    [Fact]
    public void A_write_ends_early_and_the_rest_gives_the_same_screen()
    {
        var output = Encoding.UTF8.GetBytes(
            string.Concat(Enumerable.Range(0, 200).Select(i => $"{i}\r\n\e[2J\e[H漢{i}"))
        );
        using var whole = Create();
        using var pieces = new TestTerminal(work: 50);
        var writes = 0;

        for (var at = 0; at < output.Length; writes++)
        {
            var read = pieces.Emulator.Write(output.AsSpan(at));
            Assert.InRange(read, 1, output.Length - at);
            at += read;
        }

        Assert.InRange(writes, 10, output.Length);
        Assert.Equal(whole.Write(output).Screen(), pieces.Screen());
    }

    [Fact]
    public void Wrong_arguments_are_refused()
    {
        using var terminal = Create();
        var size = new TerminalSize(5, 5);
        var colors = TestTerminal.Colors with { Palette = [] };

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new EngineEmulator(size, -1, TestTerminal.Colors, terminal)
        );
        Assert.Throws<ArgumentException>(() => new EngineEmulator(size, 0, colors, terminal));
    }
}
