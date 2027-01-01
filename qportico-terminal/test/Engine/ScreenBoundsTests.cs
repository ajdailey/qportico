using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The limit on the work of one write, and what the screen allocates.</summary>
public sealed class ScreenBoundsTests
{
    /// <summary>What one sequence can do at most, on the largest screen.</summary>
    private const int LargestSequence = 3_000_000;

    [Theory]
    [InlineData("", "\e[J")]
    [InlineData("\e[H", "\e[2J")]
    [InlineData("\e[1000H", "\e[1J")]
    [InlineData("\e[1000H", "\n")]
    [InlineData("\e[H", "\eM")]
    [InlineData("", "\e[500S")]
    [InlineData("", "\e[500T")]
    [InlineData("\e[H", "\e[L")]
    [InlineData("\e[H", "\e[M")]
    [InlineData("\e[H", "\e['}")]
    [InlineData("\e[H", "\e['~")]
    [InlineData("\e[H", "\e[ @")]
    [InlineData("\e[H", "\e[ A")]
    [InlineData("\e[H", "\e[@")]
    [InlineData("\e[H", "\e[P")]
    [InlineData("\e[H", "\e[X")]
    [InlineData("", "\e#8")]
    [InlineData("", "a\e[999b")]
    [InlineData("\e[4h", "a\e[999b")]
    [InlineData("\e[4h", "漢")]
    [InlineData("\e[4h", "a\r")]
    [InlineData("\e[?69h\e[2;999s\e[1000;2H", "\n")]
    [InlineData("\e[?69h\e[2;999s", "\e[S")]
    [InlineData("\e[?69h\e[2;999s", "\e[T")]
    [InlineData("\e[?69h\e[2;999s\e[1;2H", "\e[2M")]
    [InlineData("\e[?69h\e[1;2s\e[1000;1H", "aaaaaaaa")]
    [InlineData("\e[?69h\e[1;2s\e[1000;1H", "漢")]
    [InlineData("\e[?69h\e[1;2s\e[1000;1H", "x\e[999b\n")]
    [InlineData("\e[?69h\e[1;2s\e[1000;1H", "漢\e[999b")]
    [InlineData("", "x\e[999b\n")]
    [InlineData("", "\e[1000S")]
    [InlineData("", "\e#8\e[999S")]
    [InlineData("\e[?69h\e[999;1000s", "\e[2J\e[S")]
    [InlineData("", "\e[?1049h")]
    [InlineData("", "\e[?1047h\e[?1047l")]
    [InlineData("", "\ec")]
    [InlineData("", "\e]8;;a\a")]
    public void Work_ends_a_write_early(string start, string repeated)
    {
        var screen = new TestScreen(1000, 1000, scrollback: 0).Write(start);
        var output = Encoding.UTF8.GetBytes(
            string.Concat(Enumerable.Repeat(repeated, 4_000_000 / repeated.Length))
        );

        for (var at = 0; at < output.Length && at < 100_000; )
        {
            var read = screen.WriteOnce(output.AsSpan(at));
            var work = screen.Budget.Done;
            Assert.InRange(read, 1, output.Length - at - 1);
            Assert.InRange(work, WorkBudget.Limit, WorkBudget.Limit + LargestSequence);
            at += Math.Max(read, 40_000);
            at += output.Length > at && (output[at] & 0xC0) == 0x80 ? 1 : 0;
            at += output.Length > at && (output[at] & 0xC0) == 0x80 ? 1 : 0;
        }
    }

    /// <summary>
    /// Each sequence counts at least the cells it copies or clears one by one. 40 rows of 40 cells
    /// scroll inside margins, for example.
    /// </summary>
    [Theory]
    [InlineData("a", 0)]
    [InlineData("\r", 0)]
    [InlineData("\e[5;5H", 0)]
    [InlineData("\e[J", 40)]
    [InlineData("\e[K", 40)]
    [InlineData("\e[X", 1)]
    [InlineData("\e[@", 40)]
    [InlineData("\e[P", 40)]
    [InlineData("\e[S", 40)]
    [InlineData("\e[L", 40)]
    [InlineData("\e['}", 1600)]
    [InlineData("\e[ @", 1600)]
    [InlineData("a\e[39b", 100)]
    [InlineData("\e#8", 40)]
    [InlineData("\e[?69h\e[S", 40)]
    [InlineData("\e[?69h\e[2;39s\e[S", 1500)]
    [InlineData("\e[?69h\e[2;39s\e[T", 1500)]
    public void Work_is_counted(string sequence, int least)
    {
        var screen = new TestScreen(40, 40);

        screen.WriteOnce(Encoding.UTF8.GetBytes(sequence));

        Assert.InRange(screen.Budget.Done, least, 10 * least);
    }

    [Fact]
    public void Restoring_the_budget_continues()
    {
        var budget = new WorkBudget();
        budget.Add(WorkBudget.Limit - 1);
        Assert.False(budget.IsSpent);
        budget.Add(1);
        Assert.True(budget.IsSpent);

        budget.Restore();

        Assert.False(budget.IsSpent);
        Assert.Equal(2_000_000, WorkBudget.Limit);
    }

    [Theory]
    [InlineData("The quick brown fox jumps over the lazy dog\r\n")]
    [InlineData("1\r\n22\r\n333\r\n\e[3J")]
    [InlineData("漢字é\U0001F600e\u0301\u0302\r\n")]
    [InlineData("\e[1;4;31;42mcolored\e[m text\e[K\r\n")]
    [InlineData("\e[H\e[J\e[5Lx\e[5M\e[3@\e[2P\e[4X\e[20b\e['}\e['~\e[S\e[T\eM\e#8")]
    [InlineData("\e[?69h\e[3;9s\e[2;4r\e[Habcdefghijk\e[S\e[T\e[?69l\e[r")]
    [InlineData("\e(0lqqk\e(B\e7\e[5;5H\e8\t\e[Z\eH\e[g\e[?6h\e[?6l")]
    [InlineData("\e[4habc漢\e[4l\r")]
    [InlineData("\e[1;38;5;200;48:2::1:2:3;4:3mx\e[0m\e[?25l\e[?25h\e[?1h\e=\e>\e[3 q\a")]
    [InlineData("\e[?1049h\e]8;id=a;http://a/\ax\e]8;;\a\e[?1049l\e[?2004s\e[?2004r\e[!p")]
    [InlineData("\e]4;1;#123456;2;rgb:1/2/3\a\e]104;1\a\e]11;#fff\a\e]111\a**\u0018B0100")]
    public void Output_allocates_nothing(string repeated)
    {
        var output = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(repeated, 200)));
        // The scrollback is full before the measurement and drops old pages during it.
        var screen = new TestScreen(80, 24, int.MaxValue, pool: new PagePool(3));
        while (screen.Screen.Scrollback.End > 0 && screen.Rows.First == 0)
        {
            screen.Write(output);
        }
        screen.Write(output);

        // The runtime itself can allocate once, while it compiles; the screen would each round.
        var allocated = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 5; i++)
            {
                screen.Write(output);
            }
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void A_cell_takes_20_bytes()
    {
        // The runtime itself can allocate once, while it compiles; the row would each round.
        var allocated = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var row = new Row(1000);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(1000, row.Columns);
        }

        Assert.InRange(allocated, 20_000, 20_200);
    }
}
