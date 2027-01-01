using QPortico.Core.Terminal;

namespace QPortico.Core.Tests.Terminal;

public sealed class WordCharactersTests
{
    [Theory]
    [InlineData("")]
    [InlineData("_-./~@%+#=&?\\:")]
    [InlineData("$→\U0001F600漢\uE0B0")]
    [InlineData("aa")]
    [InlineData("\u0940")]
    public void Characters_that_show_are_accepted(string text)
    {
        Assert.True(WordCharacters.TryCreate(text, out var words));
        Assert.Equal(text, words.Text);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("a\u00A0")]
    [InlineData("a\tb")]
    [InlineData("\n")]
    [InlineData("\0")]
    [InlineData("\u007F")]
    [InlineData("\u200B")]
    [InlineData("\u202E")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("e\u0301")]
    [InlineData("\u20DD")]
    public void Characters_that_never_stand_in_a_cell_alone_are_refused(string text)
    {
        Assert.False(WordCharacters.TryCreate(text, out var words));
        Assert.Null(words);
    }

    /// <summary>The test runner replaces half a character in the data of a theory.</summary>
    [Fact]
    public void Half_a_character_is_refused()
    {
        Assert.False(WordCharacters.TryCreate("a\uD83D", out _));
        Assert.False(WordCharacters.TryCreate("\uDE00a", out _));
    }

    [Fact]
    public void The_length_is_limited()
    {
        Assert.True(WordCharacters.TryCreate(new string('-', 256), out _));
        Assert.False(WordCharacters.TryCreate(new string('-', 257), out _));
    }
}
