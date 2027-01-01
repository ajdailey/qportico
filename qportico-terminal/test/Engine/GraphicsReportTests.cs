using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What a program learns about pictures and the size of a cell.</summary>
public sealed class GraphicsReportTests
{
    private const string Queries =
        "\e[14t\e[16t\e[?1;1S\e[?1;2S\e[?1;3;256S\e[?1;4S\e[?2;1S\e[?2;3;9;9S\e[?2;4S\e[?3;1S\e[?1;9S";

    [Theory]
    [InlineData("\e[14t", "\e[4;65;120t")]
    [InlineData("\e[16t", "\e[6;13;6t")]
    [InlineData("\e[?1;1S", "\e[?1;0;256S")]
    [InlineData("\e[?1;1;0S", "\e[?1;0;256S")]
    [InlineData("\e[?1;2S", "\e[?1;0;256S")]
    [InlineData("\e[?1;4S", "\e[?1;0;256S")]
    [InlineData("\e[?1;3;256S", "\e[?1;0;256S")]
    [InlineData("\e[?1;3;1024S", "\e[?1;3S")]
    [InlineData("\e[?1;3S", "\e[?1;3S")]
    [InlineData("\e[?1;5S", "\e[?1;2S")]
    [InlineData("\e[?1S", "\e[?1;2S")]
    [InlineData("\e[?2;1S", "\e[?2;0;120;65S")]
    [InlineData("\e[?2;1;0S", "\e[?2;0;120;65S")]
    [InlineData("\e[?2;2S", "\e[?2;0;120;65S")]
    [InlineData("\e[?2;4S", "\e[?2;0;4096;4096S")]
    [InlineData("\e[?2;3;100;100S", "\e[?2;3S")]
    [InlineData("\e[?2;0S", "\e[?2;2S")]
    [InlineData("\e[?3;1S", "\e[?3;1S")]
    [InlineData("\e[?S", "\e[?0;1S")]
    public void A_query_has_an_answer(string output, string reply)
    {
        var screen = new TestScreen();
        screen.Interpreter.Pictures.Cell = new(6, 13);

        Assert.Equal(reply, screen.Write(output).TakeReplies());
    }

    /// <summary>The sides are not mixed up, and each has the limit of a picture.</summary>
    [Fact]
    public void The_size_for_a_picture_is_the_screen_up_to_the_largest_picture()
    {
        var screen = new TestScreen(200, 100);
        screen.Interpreter.Pictures.Cell = new(20, 41);

        screen.Write("\e[?2;1S\e[14t");

        Assert.Equal("\e[?2;0;4000;4096S\e[4;4100;4000t", screen.TakeReplies());
    }

    [Fact]
    public void Without_pictures_no_answer_tells_of_them_or_of_the_cell()
    {
        var screen = new TestScreen();
        screen.Interpreter.SetPictures(false);

        Assert.Equal("", screen.Write(Queries).TakeReplies());
        Assert.Equal("\e[?64;21;22c\e[?64;21;22c", screen.Write("\e[c\eZ").TakeReplies());
        Assert.Equal("\e[8;5;20t", screen.Write("\e[18t").TakeReplies());

        screen.Interpreter.SetPictures(true);
        var before = screen.ReplyCount;
        screen.Write(Queries);
        Assert.Equal(11, screen.ReplyCount - before);
    }

    /// <summary>These answers end a write as all others do.</summary>
    [Theory]
    [InlineData("\e[14t")]
    [InlineData("\e[?2;4S")]
    [InlineData("\e[?65535;1S")]
    public void Answers_end_a_write_early(string query)
    {
        var output = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(query, 2000)));
        var screen = new TestScreen();

        var read = screen.WriteOnce(output);

        Assert.InRange(read, 1, output.Length - 1);
        Assert.InRange(screen.TakeReplies().Length, Replies.Limit, Replies.Limit + 17);
    }

    [Theory]
    [InlineData(0, 0, "\e[6;4;4t")]
    [InlineData(-5, int.MinValue, "\e[6;4;4t")]
    [InlineData(int.MaxValue, 300, "\e[6;256;256t")]
    [InlineData(4, 256, "\e[6;256;4t")]
    public void The_size_of_a_cell_has_limits(int width, int height, string reply)
    {
        using var terminal = new TestTerminal();

        terminal.Emulator.SetCellPixels(new CellPixels(width, height));

        Assert.Equal(reply, terminal.Write("\e[16t").TakeReplies());
        terminal.Write(PictureCheck.Dots(3, 3));
        Assert.NotEmpty(terminal.Frame.Pictures);
    }
}
