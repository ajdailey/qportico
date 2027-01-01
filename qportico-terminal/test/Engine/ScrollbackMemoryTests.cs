using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Measures the memory of a full scrollback. The collection keeps other tests from running.
/// </summary>
[Collection(nameof(MemoryTests))]
public sealed class ScrollbackMemoryTests
{
    private const int Megabyte = 1 << 20;

    [Fact]
    public void A_terminal_keeps_at_most_256_megabytes_of_rows() =>
        Assert.Equal(256L * Megabyte, (long)PagePool.Most * Page.Words * sizeof(uint));

    /// <summary>Output chosen to need much memory per byte, without a limit on the rows.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\e[60S")]
    [InlineData("text\r\n")]
    [InlineData("\e[41mx\e[42my")]
    [InlineData("\u0416")]
    [InlineData("e\u0301\u0302\u0303")]
    [InlineData("\e[200Gx\n")]
    public void Endless_output_stays_within_the_pages(string repeated)
    {
        const int Pages = 16;
        var output = Encoding.UTF8.GetBytes(
            string.Concat(Enumerable.Repeat(repeated, 65_536 / repeated.Length))
        );
        var pool = new PagePool(Pages);
        var before = LiveMemory.Measure();
        var screen = new TestScreen(200, 60, int.MaxValue, pool: pool);
        while (screen.Rows.First == 0)
        {
            screen.Write(output);
        }
        for (var i = 0; i < 20; i++)
        {
            screen.Write(output);
        }

        var used = LiveMemory.Measure() - before;

        Assert.InRange(pool.Count, Pages - 1, Pages);
        // The rows, and about 4 MB for the screen and its tables.
        Assert.InRange(used, long.MinValue, Pages * Megabyte / 4 + 5 * Megabyte);
        screen.Resize(7, 60);
        used = LiveMemory.Measure() - before;
        Assert.InRange(used, long.MinValue, Pages * Megabyte / 4 + 5 * Megabyte);
        screen.Write("\ec");
        Assert.Equal(1, pool.Count);
    }
}
