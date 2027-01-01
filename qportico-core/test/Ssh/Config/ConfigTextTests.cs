using QPortico.Core.Ssh.Config;

namespace QPortico.Core.Tests.Ssh.Config;

public sealed class ConfigTextTests
{
    [Theory]
    [InlineData("User me", "User", "me")]
    [InlineData("  \tUser\t me \t\r", "User", "me")]
    [InlineData("User=me", "User", "me")]
    [InlineData("User = me", "User", "me")]
    [InlineData("User==me", "User", "=me")]
    [InlineData("\"User\" me", "User", "me")]
    [InlineData("User", "User", "")]
    [InlineData("\uFEFFUser me", "User", "me")]
    public void A_line_is_a_keyword_and_a_value(string line, string keyword, string value) =>
        Assert.Equal([new ConfigLine(1, keyword, value)], ConfigText.Lines("a", line));

    [Fact]
    public void Lines_keep_their_numbers() =>
        Assert.Equal(
            [new ConfigLine(3, "User", "me"), new ConfigLine(5, "Port", "1")],
            ConfigText.Lines("a", "# one\r\n\r\nUser me\r\n   # two\nPort 1\n")
        );

    [Theory]
    [InlineData("a b\tc", "a|b|c")]
    [InlineData("a # b", "a")]
    [InlineData("a#b", "a#b")]
    [InlineData("a\"b c\"d", "ab cd")]
    [InlineData("'a \" b' \"c ' d\"", "a \" b|c ' d")]
    [InlineData(@"a\ b", "a b")]
    [InlineData(@"""a\ b""", @"a\ b")]
    [InlineData(@"C:\a\b \\c \""d", @"C:\a\b|\c|""d")]
    [InlineData("\"\" a", "|a")]
    [InlineData("", "")]
    public void Quotation_marks_and_backslashes_hold_a_word_together(string value, string words) =>
        Assert.Equal(words, string.Join('|', ConfigText.Words(value)!));

    [Theory]
    [InlineData("\"a b")]
    [InlineData("a 'b")]
    [InlineData("a \uFFFD")]
    public void A_value_without_an_end_or_in_another_encoding_is_damaged(string value) =>
        Assert.Null(ConfigText.Words(value));

    [Fact]
    public void A_line_at_the_bound_is_read_and_a_longer_one_is_not()
    {
        var longest = "User ".PadRight(ConfigText.LongestLine, 'a');

        Assert.Single(ConfigText.Lines("a", longest));
        var failure = Assert.Throws<ConfigException>(() =>
            ConfigText.Lines("a", "\n" + longest + "a")
        );
        Assert.Equal((ConfigProblem.TooMuch, 2), (failure.Problem, failure.Line));
    }

    [Fact]
    public void A_failure_shows_no_control_characters()
    {
        var failure = new ConfigException(ConfigProblem.Unreadable, "a\nb", 3, "no \u001b c\nd");

        Assert.DoesNotContain(failure.Message, char.IsControl);
        Assert.Equal("a\nb", failure.Path);
    }

    [Fact]
    public void A_zero_byte_is_no_text() =>
        Assert.Equal(
            ConfigProblem.Unreadable,
            Assert.Throws<ConfigException>(() => ConfigText.Lines("a", "User a\0b")).Problem
        );
}
