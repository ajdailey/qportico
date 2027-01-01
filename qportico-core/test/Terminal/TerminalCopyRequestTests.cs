using QPortico.Core.Terminal;

namespace QPortico.Core.Tests.Terminal;

public sealed class TerminalCopyRequestTests
{
    [Theory]
    [InlineData("ls -l\tx\r\ncd 漢字\n", "ls -l\tx\ncd 漢字\n")]
    [InlineData("rm \u202Ea\u200Bb\u2028c", "rm \uFFFDa\uFFFDb\uFFFDc")]
    [InlineData("a\u2066b\u3164\U000E0041c", "a\uFFFDb\uFFFD\uFFFDc")]
    [InlineData("a\rb", "a\uFFFDb")]
    [InlineData("\uFEFF", "\uFFFD")]
    [InlineData("", "")]
    public void What_does_not_show_is_marked(string text, string shown)
    {
        var request = new TerminalCopyRequest(text);

        Assert.Equal((text, shown), (request.TextToCopy, request.TextToShow));
    }

    [Fact]
    public void It_does_not_tell_its_text_by_accident() =>
        Assert.DoesNotContain(
            "private",
            $"{new TerminalCopyRequest("private")}",
            StringComparison.Ordinal
        );
}
