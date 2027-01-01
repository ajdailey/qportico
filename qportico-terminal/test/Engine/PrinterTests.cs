using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>What the recorded cases do not show: flags, limits and small screens.</summary>
public sealed class PrinterTests
{
    [Theory]
    [InlineData("abcdefg", "abcde|fg|", "0")]
    [InlineData("abcde", "abcde||", "")]
    [InlineData("abcd漢", "abcd|漢_|", "0")]
    [InlineData("abcde\r\nfg", "abcde|fg|", "")]
    [InlineData("\e[3;1Habcdefg", "|abcde|fg", "1")]
    // Outside the region the cursor stays in the last row, so no text goes on.
    [InlineData("\e[1;2r\e[3;1Habcdefg", "||fgcde", "")]
    [InlineData("\e[1;2r\e[2;1Habcdefg", "abcde|fg|", "0")]
    [InlineData("\e[?69h\e[2;4s\e[1;2Habcdefg", " abc| def| g", "")]
    [InlineData("\e[?69h\e[2;4s\e[1;5Hab", "    a| b|", "")]
    [InlineData("\e[?7labcdefg", "abcdg||", "")]
    [InlineData("\e[?7labcd漢x", "abcdx||", "")]
    [InlineData("\e[?7lab\e[?7hcdef", "abcde|f|", "0")]
    public void Text_wraps_and_records_where_it_goes_on(string output, string text, string wrapped)
    {
        var screen = new TestScreen(5, 3).Write(output);

        Assert.Equal((text, wrapped), (screen.Text, screen.Wrapped));
        screen.Check();
    }

    [Theory]
    [InlineData("\e[K", "0,1")]
    [InlineData("\e[1;1H\e[K", "1")]
    [InlineData("\e[1;3H\e[K", "1")]
    [InlineData("\e[1;3H\e[9X", "1")]
    [InlineData("\e[1;3H\e[X", "0,1")]
    [InlineData("\e[1;3H\e[1K", "0,1")]
    [InlineData("\e[1;5H\e[1K", "1")]
    [InlineData("\e[1;1H\e[P", "1")]
    [InlineData("\e[1;1H\e[@", "0,1")]
    [InlineData("\e[2;1H\e[K", "")]
    [InlineData("\e[2;2H\e[K", "0")]
    [InlineData("\e[2;1H\e[J", "")]
    [InlineData("\e[2;1H\e[L", "2")]
    [InlineData("\e[2;1H\e[M", "")]
    [InlineData("\e[3;1H\e[M", "0")]
    [InlineData("\e[1;1H\e[M", "0")]
    [InlineData("\e[2;2H\e[1J", "1")]
    [InlineData("\e[2;5H\e[1J", "")]
    [InlineData("\e[S", "0")]
    [InlineData("\e[T", "1,2")]
    [InlineData("\e[2T", "2")]
    [InlineData("\e[1;2r\e[T", "")]
    [InlineData("\e[1;2r\e[S", "")]
    [InlineData("\e#8", "")]
    [InlineData("\e[?69h\e[2;3s\e[2;4r\e[S", "")]
    public void A_change_of_either_side_ends_a_wrapped_line(string change, string wrapped)
    {
        // Rows 0 and 1 go on in the next one.
        var screen = new TestScreen(5, 4).Write("abcdefghijklm");
        Assert.Equal("0,1", screen.Wrapped);

        Assert.Equal(wrapped, screen.Write(change).Wrapped);
        screen.Check();
    }

    [Theory]
    [InlineData("a漢b", "ab")]
    [InlineData("漢\u0301", "")]
    [InlineData("a漢\u0301", "a")]
    [InlineData("a漢\e[b", "a")]
    [InlineData("a\u0301b\u0301", "a\u0301b\u0301")]
    [InlineData("a\nb\u001Ac", "ab\u2426c")]
    [InlineData("\e[4ha漢b", "ab")]
    public void A_screen_of_one_column_shows_no_wide_character(string output, string text)
    {
        var screen = new TestScreen(1, 1).Write(output);

        Assert.Equal(text, string.Concat(screen.Kept).Replace("\\", "") + screen.Text);
        screen.Check();
    }

    /// <summary>In origin mode a restored cursor moves into margins set since then.</summary>
    [Fact]
    public void A_restored_wrap_ends_when_the_cursor_moves()
    {
        const string Saved = "\e[?69h\e[?6h\e[1;10Hx\e7";

        Assert.Equal("         x|y|", new TestScreen(10, 3).Write($"{Saved}\r\e8y").Text);
        Assert.Equal("    y    x||", new TestScreen(10, 3).Write($"{Saved}\e[1;5s\e8y").Text);
    }

    [Fact]
    public void A_wide_character_without_room_does_not_go_to_the_next_row()
    {
        var screen = new TestScreen(1, 3).Write("a漢漢漢b");

        Assert.Equal(("a|b|", (2, 1)), (screen.Text, screen.Cursor));
    }

    [Theory]
    [InlineData("e\u0301\u0302x", "e\u0301\u0302x")]
    [InlineData("漢\u0301x", "漢\u0301_x")]
    [InlineData("\u0301x", "x")]
    [InlineData("e\e[m\u0301x", "ex")]
    [InlineData("abcdefghij\u0301", "abcdefghij\u0301")]
    [InlineData("\e(0q\u0301", "─\u0301")]
    [InlineData("a\e[2b\u0301", "aaa\u0301")]
    [InlineData("a \u0301", "a \u0301")]
    [InlineData("\u1112\u1161\u11ABx", "\u1112\u1161\u11AB_x")]
    public void A_mark_joins_only_the_character_printed_just_before(string output, string text) =>
        Assert.Equal(text, new TestScreen(10, 1).Write(output).Text);

    [Theory]
    [InlineData("a\u202Eb\u2066c\u200Fd\u061Ce\u200Bf\uFEFFg\u2060h", "abcdefgh")]
    [InlineData("a\U000E0041b", "ab")]
    [InlineData("a\u200Dx", "a\u200Dx")]
    [InlineData("a\u200Cx", "a\u200Cx")]
    [InlineData("a\u202E\u0301x", "a\u0301x")]
    [InlineData("❤\uFE0Fx", "❤\uFE0Fx")]
    [InlineData(
        "a\u2028\u2029\uFFFE\uFDD0\uFDEF\U0001FFFF\U0010FFFEb",
        "a\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD\uFFFD\uFFFDb"
    )]
    [InlineData("\u00AD\u0600", "\u00AD\u0600")]
    public void Format_characters_and_noncharacters_do_not_reach_a_cell(
        string output,
        string text
    ) => Assert.Equal(text, new TestScreen().Write(output).Text.TrimEnd('|'));

    [Theory]
    [InlineData("a", 15, 16)]
    [InlineData("a", 16, 17)]
    [InlineData("a", 17, 17)]
    [InlineData("漢", 40, 17)]
    public void A_character_keeps_16_marks(string first, int marks, int scalars)
    {
        var screen = new TestScreen().Write(first + new string('\u0301', marks) + "b");

        Assert.Equal(scalars, screen.Show(screen.Screen.Rows[0].TextAt(0)).Length);
        Assert.Equal(marks > 16 ? 16 : marks, screen.Screen.Clusters.Count);
    }

    [Theory]
    [InlineData(1, 2, "xx|")]
    [InlineData(9, 10, "xxxxxxxxxx|")]
    [InlineData(10, 11, "xxxxxxxxxx|x")]
    [InlineData(11, 11, "xxxxxxxxxx|x")]
    [InlineData(65535, 11, "xxxxxxxxxx|x")]
    public void A_repeat_is_limited_to_one_row(int count, int shown, string text)
    {
        var screen = new TestScreen(10, 2).Write($"x\e[{count}b");

        Assert.Equal(text, screen.Text);
        Assert.Equal(shown, screen.Text.Count(c => c == 'x'));
    }

    [Fact]
    public void Insert_mode_gives_the_same_for_a_run_as_for_single_characters()
    {
        foreach (
            var start in new[]
            {
                "漢漢漢漢漢",
                "a漢漢漢漢b",
                "\e[?69h\e[2;7sa漢漢漢漢b",
                "\e[?7l\e[?69h\e[4;7sa漢漢漢漢b",
            }
        )
        {
            for (var column = 1; column <= 10; column++)
            {
                for (var length = 1; length <= 12; length++)
                {
                    var text = "0123456789AB"[..length];
                    var before = $"{start}\e[4;41m\e[1;{column}H\e[4h";
                    var whole = new TestScreen(10, 3).Write(before + text);
                    var single = new TestScreen(10, 3).Write(before);
                    foreach (var value in text)
                    {
                        single.Write(value.ToString());
                    }
                    whole.Check();
                    Assert.True(single.Shows(whole), $"{before}{text}");
                }
            }
        }
    }

    [Fact]
    public void Line_drawing_has_one_column_per_character()
    {
        var letters = string.Concat(Enumerable.Range(0x20, 0x5F).Select(i => (char)i));

        var screen = new TestScreen(200, 1).Write($"\e(0{letters}\e(Bq");

        Assert.Equal(96, screen.Screen.Column);
        Assert.Equal(letters[..63] + " ◆▒␉␌␍␊°±␤␋┘┐┌└┼⎺⎻─⎼⎽├┤┴┬│≤≥π≠£·q", screen.Text);
        Assert.All(Enumerable.Range(0xA0, 0x3000), scalar =>
            Assert.Equal(scalar, Charsets.Shape(scalar))
        );
    }

    /// <summary>
    /// Between side margins, the rows for a run or a repeated character scroll together. The screen
    /// must be the same as when each character comes alone.
    /// </summary>
    [Fact]
    public void Characters_at_once_print_as_each_alone()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var round = 0; round < 3000; round++)
        {
            var (columns, lines) = (random.Next(2, 14), random.Next(1, 9));
            var (left, right) = (random.Next(1, columns), random.Next(1, columns + 1));
            var (top, bottom) = (random.Next(1, lines + 1), random.Next(1, lines + 1));
            string[] styles = ["", "\e[4h", "\e[?6h", "\e(0", "\e[41m", "\e[?7l"];
            var start =
                string.Concat(
                    Enumerable.Range(0, columns * lines).Select(i => (char)('A' + i % 26))
                )
                + $"\e[?69h\e[{left};{right}s\e[{top};{bottom}r{styles[random.Next(6)]}"
                + $"{styles[random.Next(6)]}\e[{random.Next(1, 9)};{random.Next(1, 14)}H";
            var character = random.Next(2) == 0 ? "x" : "漢";
            var count = random.Next(1, columns + 1);
            var name = $"{columns} by {lines}, {start} {character} {count}";

            var alone = new TestScreen(columns, lines).Write(start);
            for (var i = 0; i <= count; i++)
            {
                alone.Write(character);
            }
            var repeated = new TestScreen(columns, lines).Write($"{start}{character}\e[{count}b");
            repeated.Check();
            Assert.True(alone.Shows(repeated), name);
            var run = new TestScreen(columns, lines).Write(
                start + string.Concat(Enumerable.Repeat(character, count + 1))
            );
            run.Check();
            Assert.True(alone.Shows(run), name);
        }
    }
}
