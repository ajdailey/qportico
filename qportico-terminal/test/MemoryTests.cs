using System.Text;

namespace QPortico.Terminal.Tests;

/// <summary>Measures the memory of the process, so no other test runs at the same time.</summary>
[Collection(nameof(MemoryTests))]
[CollectionDefinition(nameof(MemoryTests), DisableParallelization = true)]
public sealed class MemoryTests : ContractTests
{
    private const int Megabyte = 1 << 20;

    [Theory]
    [InlineData("\e]2;", "a")]
    [InlineData("\e]52;c;", "QUFB")]
    [InlineData("\e]8;;http://", "a")]
    [InlineData("\ePq", "~")]
    [InlineData("\e_G", "A")]
    [InlineData("\e[", ";")]
    [InlineData("\e[", "1:")]
    [InlineData("\e[", "9")]
    [InlineData("\e[", " ")]
    [InlineData("\e", "(")]
    [InlineData("", "\e]133;A\a")]
    [InlineData("", "\e[22t")]
    [InlineData("", "\eH")]
    [InlineData("a", "\u0301")]
    [InlineData("\e[?5522h", "\e]5522;type=write\e\\")]
    public void Endless_sequences_use_bounded_memory(string start, string repeated)
    {
        using var terminal = Create();
        var chunk = Encoding.UTF8.GetBytes(
            string.Concat(Enumerable.Repeat(repeated, 65536 / repeated.Length))
        );
        terminal.Write(start);
        terminal.Write(chunk);
        var before = LiveMemory.Measure();

        for (var written = 0; written < 16 * Megabyte; written += chunk.Length)
        {
            terminal.Write(chunk);
        }

        var grown = LiveMemory.Measure() - before;
        Assert.InRange(grown, long.MinValue, 8 * Megabyte);
        Assert.Equal("x", terminal.Write("\e\\\ecx").Cell(0, 0).Text);
    }
}
