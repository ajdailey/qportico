using QPortico.App.Config;

namespace QPortico.App.Tests.Config;

public sealed class SeenHashesTests
{
    private static string Hash(int number) => number.ToString("X64", null)[^16..] + "rest";

    [Fact]
    public void The_oldest_go_first_and_the_text_reads_back()
    {
        var seen = Enumerable
            .Range(0, SeenHashes.Most + 1)
            .Aggregate(default(SeenHashes), (all, each) => all.With(Hash(each)));

        Assert.False(seen.Contains(Hash(0)));
        Assert.True(seen.Contains(Hash(1)));
        Assert.True(seen.Contains(Hash(SeenHashes.Most)));
        Assert.Equal(seen, SeenHashes.Parse(seen.ToString()));
        Assert.Equal(seen, seen.With(Hash(1)));
    }

    [Theory]
    [InlineData("0123456789ABCDE")]
    [InlineData("0123456789abcdef")]
    [InlineData("0123456789ABCDEF,")]
    [InlineData("0123456789ABCDEF\n")]
    public void Another_text_is_refused(string text) => Assert.Null(SeenHashes.Parse(text));

    [Fact]
    public void A_text_that_is_too_long_is_refused() =>
        Assert.Null(
            SeenHashes.Parse(
                string.Join(',', Enumerable.Repeat("0123456789ABCDEF", SeenHashes.Most + 1))
            )
        );
}
