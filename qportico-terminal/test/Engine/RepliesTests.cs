using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What the terminal answers, how long an answer is and how many one write gives.</summary>
public sealed class RepliesTests
{
    /// <summary>
    /// Every answer there is, with the state that makes it longest, and its length. Together with
    /// <see cref="Unanswered"/> this covers all forms of a query.
    /// </summary>
    [Theory]
    [InlineData("\e[c", "\e[?64;4;21;22c", 14)]
    [InlineData("\eZ", "\e[?64;4;21;22c", 14)]
    [InlineData("\e[>c", "\e[>41;383;0c", 12)]
    [InlineData("\e[5n", "\e[0n", 4)]
    [InlineData("\e[999;999H\e[6n", "\e[999;999R", 10)]
    [InlineData("\e[1000;1000H\e[6n", "\e[1000;1000R", 12)]
    [InlineData("\e[1000;1000H\e[?6n", "\e[?1000;1000;1R", 15)]
    [InlineData("\e[?996n", "\e[?997;1n", 9)]
    [InlineData("\e[>65535u\e[?u", "\e[?31u", 6)]
    [InlineData("\e[99999$p", "\e[65535;0$y", 11)]
    [InlineData("\e[?99999$p", "\e[?65535;0$y", 12)]
    [InlineData("\e[18t", "\e[8;1000;1000t", 14)]
    // The cell has 256 by 256 pixels.
    [InlineData("\e[14t", "\e[4;65535;65535t", 16)]
    [InlineData("\e[16t", "\e[6;256;256t", 12)]
    [InlineData("\e[?1;1S", "\e[?1;0;256S", 11)]
    [InlineData("\e[?2;1S", "\e[?2;0;4096;4096S", 17)]
    [InlineData("\e[?99999;1S", "\e[?65535;1S", 11)]
    [InlineData("\eP$qfoo\e\\", "\eP0$r\e\\", 7)]
    [InlineData("\e[999;1000r\eP$qr\e\\", "\eP1$r999;1000r\e\\", 16)]
    [InlineData("\e[?69h\e[999;1000s\eP$qs\e\\", "\eP1$r999;1000s\e\\", 16)]
    [InlineData("\eP$qt\e\\", "\eP1$r1000t\e\\", 12)]
    [InlineData("\e[5 q\eP$q q\e\\", "\eP1$r5 q\e\\", 10)]
    [InlineData("\eP$q\"p\e\\", "\eP1$r64;1\"p\e\\", 13)]
    [InlineData("\e]4;255;#ffffff;255;?\e\\", "\e]4;255;rgb:ffff/ffff/ffff\e\\", 28)]
    [InlineData("\e]12;?\a", "\e]12;rgb:ffff/aaaa/0000\a", 24)]
    [InlineData(
        "\e[1;2;3;4:5;5;7;8;9;21;53;38;2;255;255;255;48;2;255;255;255;58;2;255;255;255m\eP$qm\e\\",
        "\eP1$r0;1;4:5;5;7;8;2;3;9;21;53;38:2::255:255:255;48:2::255:255:255;58:2::255:255:255m\e\\",
        87
    )]
    public void An_answer_has_a_longest_form(string output, string reply, int length)
    {
        var screen = new TestScreen(1000, 1000, scrollback: 0, answersColors: true);
        screen.Interpreter.Pictures.Cell = new(256, 256);

        Assert.Equal(reply, screen.Write(output).TakeReplies());
        Assert.Equal(length, reply.Length);
    }

    /// <summary>The position report at the end shows that the terminal took all of it.</summary>
    [Theory]
    [MemberData(nameof(SecurityTests.Refused), MemberType = typeof(SecurityTests))]
    [InlineData("\e[1c\e[?c\e[>1c\e[=c\e[?5n\e[?15n\e[996n\e[>996n\e[x\e[1x\e[14;1t\e[14;2t")]
    public void Unanswered(string output)
    {
        var screen = new TestScreen().Write(output + "\e[H\e[6n");

        Assert.Equal("\e[1;1R", screen.TakeReplies());
    }

    /// <summary>
    /// The mark is in every place a program can put text: the title, an address, a color, a
    /// setting, the clipboard and the screen.
    /// </summary>
    [Fact]
    public void No_answer_has_text_of_the_program()
    {
        const string Mark = "FLAGWORD";
        var texts =
            $"{Mark}\e]2;{Mark}\a\e]8;id={Mark};http://{Mark}/\a{Mark}\e]52;c;{Mark}\a\e[22t";
        var queries =
            $"\eP$q{Mark}\e\\\e]4;1;{Mark}\a\e]10;{Mark}\a\e]{Mark}\a\e]4;{Mark};?\a"
            + "\e[c\e[>c\e[5n\e[6n\e[?6n\e[?996n\e[?u\e[$p\e[?$p\e[14t\e[16t\e[?1;1S\e[?2;4S\e[?;S\e[18t\e[21t\e[20t\e]4;1;?\a\e]10;?;?;?\a"
            + "\eP$qm\e\\\eP$qr\e\\\eP$qs\e\\\eP$qt\e\\\eP$q q\e\\\eP$q\"p\e\\\e]52;c;?\a\e]8;;?\a";
        var screen = new TestScreen(answersColors: true).Write(texts + queries);

        var replies = screen.TakeReplies();

        Assert.True(screen.ReplyCount > 10);
        Assert.DoesNotContain(Mark, replies, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(replies, value => value is '\r' or '\n');
    }

    [Fact]
    public void Answers_end_a_write_early_and_none_is_lost()
    {
        var output = Encoding.ASCII.GetBytes(
            string.Concat(Enumerable.Range(1, 5000).Select(i => $"\e[{i % 20 + 1}G\e[6n"))
        );
        var screen = new TestScreen();
        var sent = 0;
        screen.Replied = reply => sent += reply.Length;
        var writes = 0;

        for (var at = 0; at < output.Length; writes++)
        {
            sent = 0;
            at += screen.WriteOnce(output.AsSpan(at));
            Assert.InRange(sent, 1, Replies.Limit + 15);
        }

        Assert.InRange(writes, 5, 20);
        Assert.Equal(
            string.Concat(Enumerable.Range(1, 5000).Select(i => $"\e[1;{i % 20 + 1}R")),
            screen.TakeReplies()
        );
    }

    /// <summary>Without <c>/</c> a shell looks for a command only where the user's commands are.</summary>
    [Fact]
    public void No_answer_but_a_color_has_a_path()
    {
        var queries =
            "\e[c\eZ\e[>c\e[5n\e[6n\e[?6n\e[?996n\e[?u\e[4$p\e[?7$p\e[14t\e[16t\e[?1;1S\e[?2;1S\e[18t\e]4;1;?\a\e]10;?;?;?\a"
            + "\eP$qm\e\\\eP$qr\e\\\eP$qs\e\\\eP$qt\e\\\eP$q q\e\\\eP$q\"p\e\\\eP$qx\e\\";
        var screen = new TestScreen().Write("\e[1;4:3;38;2;1;2;3;48;5;99m" + queries);

        Assert.Equal(22, screen.ReplyCount);
        Assert.DoesNotContain('/', screen.TakeReplies());
    }

    [Theory]
    [InlineData("\e[5n")]
    [InlineData("\e]2;title\a")]
    public void The_receiver_of_an_event_must_not_write(string output)
    {
        var screen = new TestScreen();
        screen.Reported = () => screen.Write("x");

        Assert.Throws<InvalidOperationException>(() => screen.Write(output));
        Assert.Throws<InvalidOperationException>(() => screen.Write("x"));
    }

    /// <summary>A write just below the limit goes on, and one string can hold 256 queries.</summary>
    [Fact]
    public void The_answers_of_one_write_are_bounded()
    {
        var before = string.Concat(Enumerable.Repeat("\e[6n", 682)) + "\e[G";
        var pairs = string.Concat(Enumerable.Repeat(";255;?", 1000));
        var output = Encoding.ASCII.GetBytes($"{before}\e]4{pairs}\e\\x\e[6n");
        var screen = new TestScreen(answersColors: true);

        var read = screen.WriteOnce(output);

        Assert.Equal(output.Length - 5, read);
        Assert.Equal(682 + 256, screen.ReplyCount);
        Assert.InRange(screen.TakeReplies().Length, 11_000, 11_264);
    }
}
