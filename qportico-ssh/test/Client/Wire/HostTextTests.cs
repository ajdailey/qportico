using System.Text;
using QPortico.Ssh.Client.Wire;

namespace QPortico.Ssh.Tests.Client.Wire;

/// <summary>Text from the host must not move the cursor, reorder a line or forge a log line.</summary>
public sealed class HostTextTests
{
    [Theory]
    [InlineData("plain text, \u00E9 \u20AC \uD83D\uDE00", "plain text, \u00E9 \u20AC \uD83D\uDE00")]
    [InlineData("a\tb\nc", "a\tb\nc")]
    [InlineData("a\r\nb", "a\nb")]
    [InlineData("a\rb", "a?b")]
    [InlineData("a\r\r\nb", "a?\nb")]
    [InlineData("\u001B[2J", "?[2J")]
    [InlineData("a\0\a\b\u007F", "a????")]
    [InlineData("\u0085\u009B31m", "??31m")]
    [InlineData("a\u2028b\u2029", "a?b?")]
    [InlineData("\u202Eevil\u202C", "?evil?")]
    [InlineData("\u2066\u2067\u2068\u2069", "????")]
    [InlineData("\u200E\u200F\u061C", "???")]
    [InlineData("\u202A\u202B\u202D", "???")]
    [InlineData("\uDB40\uDC41", "?")]
    public void Controls_and_direction_marks_are_replaced(string text, string expected) =>
        Assert.Equal(
            expected.Replace('?', '\uFFFD'),
            WireReader.Clean(Encoding.UTF8.GetBytes(text), 100)
        );

    [Fact]
    public void Bytes_that_are_not_utf8_are_replaced() =>
        Assert.Equal("a\uFFFDb\uFFFD", WireReader.Clean([0x61, 0xFF, 0x62, 0xC3], 100));

    [Theory]
    [InlineData("a\nb\tc", "a?b?c")]
    [InlineData("a\r\nb", "a??b")]
    public void A_line_for_the_log_stays_one_line(string text, string expected) =>
        Assert.Equal(expected.Replace('?', '\uFFFD'), WireReader.CleanLine(text, 100));

    [Fact]
    public void Half_a_surrogate_pair_is_replaced()
    {
        Assert.Equal("a\uFFFD", WireReader.CleanLine("a" + '\uD83D', 100));
        Assert.Equal("\uFFFDb", WireReader.CleanLine('\uDE00' + "b", 100));
    }

    [Fact]
    public void Text_is_cut_between_characters()
    {
        Assert.Equal("abc", WireReader.CleanLine("abcdef", 3));
        Assert.Equal("ab", WireReader.CleanLine("ab\uD83D\uDE00", 3));
        Assert.Equal("ab\uD83D\uDE00", WireReader.CleanLine("ab\uD83D\uDE00c", 4));
        var long1 = new string('\u20AC', 5_000);
        Assert.Equal(long1[..1_000], WireReader.Clean(Encoding.UTF8.GetBytes(long1), 1_000));
        var lines = string.Concat(Enumerable.Repeat("\r\n", 5_000));
        Assert.Equal(
            new string('\n', 1_000),
            WireReader.Clean(Encoding.UTF8.GetBytes(lines), 1_000)
        );
        Assert.Equal("", WireReader.Clean("abc"u8, 0));
    }

    /// <summary>They could hide a part of a name, or make two names look the same.</summary>
    [Theory]
    [InlineData("a\u00ADb")]
    [InlineData("a\u200Bb")]
    [InlineData("a\u200Cb")]
    [InlineData("a\u200Db")]
    [InlineData("a\u2060b")]
    [InlineData("a\u2064b")]
    [InlineData("a\uFEFFb")]
    [InlineData("a\uFFF9b")]
    [InlineData("a\u115Fb")]
    [InlineData("a\u3164b")]
    public void Characters_that_show_nothing_are_replaced(string text) =>
        Assert.Equal(
            "a\uFFFDb",
            new WireReader(Wired.Strings(Encoding.UTF8.GetBytes(text))).ReadText()
        );

    /// <summary>Every character on its own: what is left has no control and no direction.</summary>
    [Fact]
    public void No_character_of_the_first_plane_gets_through_that_should_not()
    {
        for (var i = 0; i <= char.MaxValue; i++)
        {
            var clean = WireReader.CleanLine(((char)i).ToString(), 10);
            var c = Assert.Single(clean);
            Assert.True(c == i || c == '\uFFFD');
            Assert.False(char.IsControl(c) || char.IsSurrogate(c));
            Assert.False(c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'));
        }
    }
}
