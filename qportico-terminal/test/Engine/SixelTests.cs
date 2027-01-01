using System.Reflection;
using System.Text;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// The rules for the data of a picture. The expected pixels are those xterm 398 showed, except where a
/// comment says otherwise.
/// </summary>
public sealed class SixelTests
{
    private const string Red = "#1;2;100;0;0#1";
    private const string Green = "#2;2;0;100;0#2";

    [Theory]
    // Bits from the top, bands, repeats.
    [InlineData("@A~", "r.r|.rr|..r|..r|..r|..r")]
    [InlineData("!3@-!2@", "rrr|...|...|...|...|...|rr.")]
    [InlineData("@@$" + Green + "?@", "rg")]
    [InlineData("!0@", "r")]
    [InlineData("!@", "r")]
    [InlineData("!3;5@", "r")]
    [InlineData("!;3@", "r")]
    [InlineData("!3$@", "r")]
    [InlineData("@!3-@", "r|.|.|.|.|.|r")]
    [InlineData("@!3#1@", "rr")]
    [InlineData("@!3!2@", "rrr")]
    [InlineData("@!3\"1;1@", "rr")]
    [InlineData("!4@$" + Green + "!2?!2@", "rrgg")]
    // Bytes without a function. C0 and blanks do not end a number, others do.
    [InlineData("@\r\n\t@\0@", "rrr")]
    [InlineData("@ @", "rr")]
    [InlineData("!3 @", "rrr")]
    [InlineData("!1\n2@", "rrrrrrrrrrrr")]
    [InlineData("! 3@", "rrr")]
    [InlineData("!3%@", "r")]
    [InlineData("!3:@", "r")]
    [InlineData("!3<@", "r")]
    [InlineData("@%&'()*+,./:;<=>19@", "rr")]
    // xterm takes some bytes from 0x80 for sixels, and lets DEL end a number.
    [InlineData("@\u0080\u00A9\u00FF@", "rr")]
    [InlineData("!3\u007F@", "rrr")]
    [InlineData("!3\u00A9@", "r")]
    // Blanks at the right and below the last painted pixel do not count.
    [InlineData("@!3?", "r")]
    [InlineData("!3?-@", ".|.|.|.|.|.|r")]
    [InlineData("@-?-?", "r")]
    [InlineData("@--", "r")]
    [InlineData("", "none")]
    [InlineData("???-??", "none")]
    [InlineData("!3", "none")]
    public void Data_gives_these_pixels(string data, string pixels) =>
        Assert.Equal(pixels, PictureProbe.Decode(Red + data));

    [Theory]
    [InlineData("0;1", "\"1;1;3;2" + Red + "@", "r..|...")]
    [InlineData("0;0", "\"1;1;3;2" + Red + "@", "rkk|kkk")]
    [InlineData("", "\"1;1;3;2" + Red + "@", "rkk|kkk")]
    [InlineData("0", "\"1;1;3;2" + Red + "@", "rkk|kkk")]
    [InlineData("0;2", "\"1;1;3;2" + Red + "@", "rkk|kkk")]
    [InlineData("0;3", "\"1;1;3;2" + Red + "@", "rkk|kkk")]
    [InlineData("0;1;5", "\"1;1;3;2" + Red + "@", "r..|...")]
    [InlineData("0;1;0;4", "\"1;1;3;2" + Red + "@", "r..|...")]
    // Painting past the size; only the size is filled.
    [InlineData("0;0", "\"1;1;2;1" + Red + "?B", "kr|.r")]
    [InlineData("0;0", Red + "?@", ".r")]
    // Without a sixel there is no picture; a blank one is enough.
    [InlineData("0;0", "\"1;1;3;2", "none")]
    [InlineData("0;0", "\"1;1;3;2-$" + Red, "none")]
    [InlineData("0;1", "\"1;1;3;2?", "...|...")]
    [InlineData("0;0", "\"1;1;3;2?", "kkk|kkk")]
    [InlineData("0;0", "\"1;1;3;2\e", "none")]
    // The size after the first sixel does not count; before it the largest does.
    [InlineData("0;0", Red + "@\"1;1;3;2$", "r")]
    [InlineData("0;0", "\"1;1;3;1\"1;1;1;2?", "kkk|kkk")]
    [InlineData("0;0", "\"1;1;3;2\"1;1;1;1?", "kkk|kkk")]
    [InlineData("0;0", "\"1;1;3;2\"1;1?", "kkk|kkk")]
    [InlineData("0;0", "\"1;1;3;2;7?", "kkk|kkk")]
    [InlineData("0;1", "\"1;1;3" + Red + "@", "r")]
    [InlineData("0;1", "\"1;1;;2" + Red + "@", "r|.")]
    [InlineData("0;1", "\"1;1;3;0" + Red + "@", "r..")]
    [InlineData("0;0", "\"1;1;3;0?", "none")]
    // The pixels are square whatever the ratio.
    [InlineData("0;1", "\"2;1;2;1" + Red + "@", "r.")]
    [InlineData("9;1", "\"200;0" + Red + "@", "r")]
    // Register 0 fills with the color it has at the first sixel. xterm recolors it later.
    [InlineData("0;0", "\"1;1;3;1#0;2;0;100;0" + Red + "@", "rgg")]
    [InlineData("0;0", "\"1;1;3;1?#0;2;0;100;0" + Red + "@", "krk")]
    public void The_size_and_the_fill_follow_these_rules(
        string parameters,
        string data,
        string pixels
    ) => Assert.Equal(pixels, PictureProbe.Decode(data, parameters));

    [Theory]
    [InlineData("@", "3")]
    [InlineData("#5@", "5")]
    [InlineData("#5;2;100;0;0@", "r")]
    [InlineData("#5;2;100;0;0#6;2;0;100;0#5@", "r")]
    [InlineData("#5;2;100;\n0;0 @", "r")]
    [InlineData("#5;2;100;0;0%@", "r")]
    [InlineData("#5%2@", "5")]
    [InlineData("#3#5@", "5")]
    [InlineData("#300;2;100;0;0@", "r")]
    [InlineData("#16@#1023@#5000@#@", "kkkk")]
    [InlineData("#1023;2;100;0;0#1024@#1022@", "rk")]
    [InlineData("#1024;2;100;0;0#1023@", "r")]
    // A color applies to what is painted later. xterm recolors what is there.
    [InlineData("#5;2;100;0;0@#5;2;0;100;0@#5@", "rgg")]
    // The register keeps its color.
    [InlineData("#5;2;101;0;0@", "5")]
    [InlineData("#5;2;0;101;0@", "5")]
    [InlineData("#5;2;0;0;101@", "5")]
    [InlineData("#5;1;361;50;100@", "5")]
    [InlineData("#5;1;0;101;100@", "5")]
    [InlineData("#5;1;0;50;101@", "5")]
    [InlineData("#5;2;100;0@", "5")]
    [InlineData("#5;2;100;0;0;0@", "5")]
    [InlineData("#5;2;100;0;0;@", "5")]
    [InlineData("#5;2;;0;0@", "5")]
    [InlineData("#5;2;0;;0@", "5")]
    [InlineData("#5;2;0;0;@", "5")]
    [InlineData("#5;0;0;0;0@", "5")]
    [InlineData("#5;3;0;0;0@", "5")]
    [InlineData("#5;;0;0;0@", "5")]
    public void Registers_follow_these_rules(string data, string pixels) =>
        Assert.Equal(pixels, PictureProbe.Decode(data));

    [Fact]
    public void Registers_start_with_these_colors()
    {
        const string Expected =
            "000000 3333cc cc2121 33cc33 cc33cc 33cccc cccc33 878787 "
            + "424242 545499 994242 549954 995499 549999 999954 cccccc 000000";

        Assert.Equal(
            Expected,
            string.Join(' ', Enumerable.Range(0, 17).Select(i => PictureProbe.Color($"#{i}@")))
        );
    }

    [Theory]
    [InlineData(0, "00")]
    [InlineData(1, "02")]
    [InlineData(33, "54")]
    [InlineData(45, "73")]
    [InlineData(50, "7f")]
    [InlineData(66, "a8")]
    [InlineData(85, "d9")]
    [InlineData(99, "fd")]
    [InlineData(100, "ff")]
    public void Percent_become_these_bytes(int percent, string value)
    {
        Assert.Equal($"{value}0000", PictureProbe.Color($"#5;2;{percent};0;0@"));
        Assert.Equal($"00{value}00", PictureProbe.Color($"#5;2;0;{percent};0@"));
        Assert.Equal($"0000{value}", PictureProbe.Color($"#5;2;0;0;{percent}@"));
    }

    [Theory]
    [InlineData("0;50;100", "0000ff")]
    [InlineData("60;50;100", "ff00ff")]
    [InlineData("120;50;100", "ff0000")]
    [InlineData("180;50;100", "ffff00")]
    [InlineData("240;50;100", "00ff00")]
    [InlineData("300;50;100", "00ffff")]
    [InlineData("360;50;100", "0000ff")]
    [InlineData("0;30;50", "262673")]
    [InlineData("0;100;0", "ffffff")]
    [InlineData("0;0;100", "000000")]
    [InlineData("0;50;0", "7f7f7f")]
    // xterm takes a hue between two of these for the next one.
    [InlineData("30;50;100", "7f00ff")]
    [InlineData("90;50;100", "ff007f")]
    [InlineData("150;50;100", "ff7f00")]
    [InlineData("210;50;100", "7fff00")]
    [InlineData("270;50;100", "00ff7f")]
    [InlineData("330;50;100", "007fff")]
    [InlineData("200;75;40", "c8d9a6")]
    public void Hues_become_these_colors(string hue, string color) =>
        Assert.Equal(color, PictureProbe.Color($"#5;1;{hue}@"));

    [Theory]
    [InlineData("\e\\", "r")]
    [InlineData("\a", "r")]
    [InlineData("\u0018", "none")]
    [InlineData("\u001A", "none")]
    [InlineData("\e[2C", "none")]
    [InlineData("\e\e\\", "none")]
    [InlineData("\ec", "none")]
    [InlineData("\ePq\e\\", "none")]
    [InlineData("", "none")]
    [InlineData("\e", "none")]
    public void Only_a_complete_picture_arrives(string end, string pixels)
    {
        var probe = new PictureProbe();

        probe.Screen.Write($"a\ePq{Red}@{end}");

        Assert.Equal(pixels, PictureProbe.Show(probe.Pictures.SingleOrDefault()));
    }

    [Theory]
    [InlineData("\eP0;1$q")]
    [InlineData("\eP?0;1q")]
    [InlineData("\eP0;1 q")]
    [InlineData("\eP0:1q")]
    [InlineData("\eP$q")]
    [InlineData("\u0090q")]
    public void Other_strings_are_no_picture(string start)
    {
        var probe = new PictureProbe();

        probe.Screen.Write($"{start}{Red}@\e\\");

        Assert.Empty(probe.Pictures);
    }

    [Fact]
    public void The_owner_drops_a_picture_that_does_not_end()
    {
        foreach (var open in new[] { $"\ePq{Red}@", $"\ePq{Red}@\e" })
        {
            var probe = new PictureProbe();
            probe.Screen.Write(open);
            Assert.True(probe.Screen.Interpreter.HiddenBytes > 0);

            probe.Screen.Interpreter.ShowOutput();
            probe.Screen.Write("@\e\\x");

            Assert.Empty(probe.Pictures);
            Assert.Equal("@x||||", probe.Screen.Text);
        }
    }

    [Fact]
    public void Pictures_share_no_state()
    {
        var probe = new PictureProbe().Send("\"1;1;3;2#5;2;100;0;0@-!3", "0;0").Send("@#5@");

        Assert.Equal(["rkk|kkk", "35"], probe.Pictures.Select(PictureProbe.Show));
    }

    /// <summary>The probe takes the picture, so the program gets no answer and the text stays.</summary>
    [Fact]
    public void A_picture_changes_nothing_on_the_screen()
    {
        var probe = new PictureProbe();

        probe.Screen.Write($"ab\ePq{Red}@\e\\c");

        Assert.Equal("abc||||", probe.Screen.Text);
        Assert.Equal("", probe.Screen.TakeReplies());
        Assert.Empty(probe.Screen.Events);
        Assert.Equal("abc||||", new TestScreen().Write($"ab\ePq{Red}@\e\\c").Text);
    }

    [Fact]
    public void A_picture_ends_what_the_text_before_it_started()
    {
        const string Header = "**\u0018B00000000000000\r";

        Assert.Single(new TestScreen().Write(Header).Events);
        Assert.Empty(new TestScreen().Write($"{Header[..9]}\ePq\e\\{Header[9..]}").Events);
        Assert.Equal("a||||", new TestScreen().Write("a\ePq\e\\\u0301\e[3b").Text);
    }

    [Theory]
    [InlineData("0;0", "\"1;1;9;8#5;2;100;0;0#5!12@$!3?#6;1;120;50;100~-\r\n!7A#0;2;0;0;99@")]
    [InlineData("", "#5;2;100;0;0!65~!70?@-!4096B$?-~\"1;1;5;5!3;4~\u00A9!3~")]
    public void Cuts_do_not_change_the_picture(string parameters, string data)
    {
        var output = Encoding.Latin1.GetBytes($"\eP{parameters}q{data}\e\\x");
        var expected = PictureProbe.Pixels(new PictureProbe().Send(data, parameters).Picture);

        for (var size = 1; size < output.Length; size++)
        {
            // Two parts, parts of this size, and a pause after each call of the parser.
            foreach (
                var (first, next, work) in new[] { (size, output.Length, 1 << 20), (size, size, 1) }
            )
            {
                var probe = new PictureProbe(work);
                probe.Screen.Write(output.AsSpan(0, first));
                foreach (var piece in output[first..].Chunk(next))
                {
                    probe.Screen.Write(piece);
                }
                Assert.Equal(expected, PictureProbe.Pixels(probe.Picture));
                Assert.Equal("x||||", probe.Screen.Text);
            }
        }
    }

    /// <summary>
    /// Output of two programs for a red disc on a transparent ground, 320 by 200. One drops the
    /// transparency and gives a red rectangle.
    /// </summary>
    [Theory]
    [InlineData("disc-chafa.six", 216, true, 0xFFFF_0000)]
    [InlineData("disc-img2sixel.six", 200, false, 0xFFF8_0000)]
    public void Recorded_pictures_show_a_disc(string name, int height, bool isDisc, uint red)
    {
        var probe = new PictureProbe();
        probe.Screen.Write(Read(name));
        var picture = probe.Picture;
        Assert.Equal((320, height), (picture.Width, picture.Height));

        var pixels = PictureProbe.Pixels(picture);
        for (var i = 0; i < pixels.Length; i++)
        {
            var (x, y) = (i % 320 - 160, i / 320 - 100);
            var expected = !isDisc || x * x + y * y < 8000 ? red : 0;
            Assert.True(pixels[i] == expected, $"{pixels[i]:x} at {i}");
        }
    }

    private static byte[] Read(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
