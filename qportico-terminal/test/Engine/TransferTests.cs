using System.Text;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// The start of a ZMODEM transfer. The headers are those of <c>sz</c> and <c>rz</c> of lrzsz 0.12,
/// recorded.
/// </summary>
public sealed class TransferTests
{
    private const string FromHost = "**\u0018B00000000000000\r";
    private const string ToHost = "**\u0018B0100000023be50\r";
    private const string ToHostEscaped = "**\u0018B0100000063f694\r";

    [Theory]
    [InlineData($"rz\r{FromHost}", "transfer FromHost")]
    [InlineData(ToHost, "transfer ToHost")]
    [InlineData(ToHostEscaped, "transfer ToHost")]
    [InlineData("**\u0018B0100000023BE50\r", "transfer ToHost")]
    [InlineData($"a*{FromHost}", "transfer FromHost")]
    [InlineData($"text\e[1m{FromHost}", "transfer FromHost")]
    [InlineData($"**\u0018{FromHost}", "transfer FromHost")]
    [InlineData($"**\u0018B00{FromHost}", "transfer FromHost")]
    [InlineData($"**\u0018B00000000000000{FromHost}", "transfer FromHost")]
    // The checksum, the type, the length, the form and what stands between must be right.
    [InlineData("**\u0018B0100000023be51\r", null)]
    [InlineData("**\u0018B0100000024be50\r", null)]
    [InlineData("**\u0018B02000000004483\r", null)]
    [InlineData("**\u0018B00*\u0018B00000000000000\r", null)]
    [InlineData("**\u0018B0000000000000\r", null)]
    [InlineData("**\u0018B000000000000000\r", null)]
    [InlineData("**\u0018B0000000000000g\r", null)]
    [InlineData("**\u0018b00000000000000\r", null)]
    [InlineData("**\u0018A00000000000000\r", null)]
    [InlineData("*\u0018B00000000000000\r", null)]
    [InlineData("**\u0018B00000000000000\n", null)]
    [InlineData("**B00000000000000\r", null)]
    [InlineData("**\0\u0018B00000000000000\r", null)]
    [InlineData("**\u0018\u0018B00000000000000\r", null)]
    [InlineData("**\u0018B0000000\e[m0000000\r", null)]
    [InlineData("**\u0018B0000000é0000000\r", null)]
    [InlineData("**\u0018B0000000\e]2;\a0000000\r", null)]
    [InlineData("*é*\u0018B00000000000000\r", null)]
    [InlineData("**x\u0018B00000000000000\r", null)]
    [InlineData("\e]2;**\u0018B00000000000000", null)]
    [InlineData("\e_**\u0018B00000000000000\r", null)]
    public void A_transfer_starts_with_a_header(string output, string? transfer)
    {
        var bytes = Encoding.UTF8.GetBytes(output);
        for (var size = 1; size <= bytes.Length; size++)
        {
            var screen = new TestScreen();
            foreach (var piece in bytes.Chunk(size))
            {
                screen.Write(piece);
            }
            Assert.Equal(transfer == null ? [] : [transfer], screen.Events);
            Assert.Equal("", screen.TakeReplies());
        }
    }

    /// <summary>The bytes after the header belong to whoever takes the transfer.</summary>
    [Fact]
    public void A_write_ends_right_after_the_header()
    {
        var before = Encoding.ASCII.GetBytes(new string('a', 3000) + FromHost);
        byte[] output = [.. before, 0x8A, 0x11, .. "next"u8, .. Encoding.ASCII.GetBytes(ToHost)];
        var screen = new TestScreen();

        Assert.Equal(before.Length, screen.WriteOnce(output));
        Assert.Equal(["transfer FromHost"], screen.Events);

        Assert.Equal(output.Length - before.Length, screen.WriteOnce(output.AsSpan(before.Length)));
        Assert.Equal(["transfer FromHost", "transfer ToHost"], screen.Events);
    }

    /// <summary>Without a receiver the header has no effect but its text.</summary>
    [Fact]
    public void A_header_shows_as_text()
    {
        var screen = new TestScreen(20, 2).Write($"\e[1mab\r\n{FromHost}");

        Assert.Equal("ab|**B00000000000000", screen.Text);
        Assert.Equal((2, 1), screen.Cursor);
        Assert.True(screen.Shows(new TestScreen(20, 2).Write("\e[1mab\r\n**B00000000000000\r")));
    }

    [Fact]
    public void Many_headers_are_reported_one_per_write()
    {
        var output = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(ToHost, 50)));
        var screen = new TestScreen();

        var writes = 0;
        for (var at = 0; at < output.Length; writes++)
        {
            at += screen.WriteOnce(output.AsSpan(at));
            Assert.Equal(writes + 1, screen.Events.Count);
        }

        Assert.Equal(50, writes);
    }
}
