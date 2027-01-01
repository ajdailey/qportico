using QPortico.App.Config;

namespace QPortico.App.Tests.Config;

/// <summary>The lines that may always start.</summary>
public sealed class CommandHashesTests
{
    [Fact]
    public void Only_the_line_as_written_with_its_program_counts()
    {
        var allowed = default(CommandHashes).With("mock %h", "/bin/mock");

        Assert.True(allowed.Contains("mock %h", "/bin/mock"));
        foreach (var other in new[] { "mock  %h", "mock %h ", "Mock %h", "mock %n", "" })
        {
            Assert.False(allowed.Contains(other, "/bin/mock"));
        }
        Assert.False(allowed.Contains("mock %h", "/other/mock"));
        Assert.Equal(64, allowed.ToString().Length);
        Assert.Equal(allowed, CommandHashes.Parse(allowed.ToString()));
    }

    [Fact]
    public void The_oldest_goes_first_and_a_repeat_is_the_newest()
    {
        var all = Enumerable
            .Range(0, CommandHashes.Most)
            .Aggregate(default(CommandHashes), (lines, each) => lines.With($"mock {each}", "a"))
            .With("mock 0", "a")
            .With("more", "a");

        Assert.True(all.Contains("mock 0", "a"));
        Assert.False(all.Contains("mock 1", "a"));
        Assert.True(all.Contains("mock 2", "a"));
        Assert.Equal(all, CommandHashes.Parse(all.ToString()));
    }

    /// <summary>A part of a hash would let another line through.</summary>
    [Theory]
    [InlineData(16)]
    [InlineData(63)]
    [InlineData(65)]
    public void A_hash_of_another_length_is_refused(int length) =>
        Assert.Null(CommandHashes.Parse(new string('A', length)));

    [Fact]
    public void Another_text_is_refused()
    {
        var hash = new string('A', 64);

        Assert.Null(CommandHashes.Parse(new string('a', 64)));
        Assert.Null(CommandHashes.Parse(hash + ","));
        Assert.Null(CommandHashes.Parse(hash + "," + hash[1..] + "\n"));
        Assert.Null(
            CommandHashes.Parse(string.Join(',', Enumerable.Repeat(hash, CommandHashes.Most + 1)))
        );
    }
}
