using System.Globalization;
using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Changes of the size: the text, the cursor and what the screen shows of it.</summary>
public sealed class ReflowTests
{
    private static readonly string[] _characters =
    [
        "a",
        "b",
        "c",
        "x",
        "é",
        "漢",
        "字",
        "e\u0301",
        "漢\u0301\u0302",
    ];

    /// <summary>
    /// Compares with a plain wrapping of the lines that were printed. The cursor stays on its
    /// character.
    /// </summary>
    [Fact]
    public void Random_text_is_wrapped_as_if_it_was_printed_at_the_new_width()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var round = 0; round < 800; round++)
        {
            var columns = random.Next(2, 30);
            var screen = new TestScreen(columns, random.Next(1, 12));
            var lines = Enumerable
                .Range(0, random.Next(1, 20))
                .Select(_ =>
                    random.GetItems(_characters, random.Next(random.Next(4) == 0 ? 90 : 9))
                )
                .ToArray();
            screen.Write(string.Join("\r\n", lines.Select(line => string.Concat(line))));
            var steps = new StringBuilder(
                $"seed {TestSettings.FuzzSeed}, round {round}: {columns}"
            );
            for (var step = 0; step < 5; step++)
            {
                if (MoveToText(random, screen, Wrap(lines, columns)) is not { } place)
                {
                    break;
                }

                columns = random.Next(2, 30);
                steps.Append(CultureInfo.InvariantCulture, $", {columns}");
                screen.Resize(columns, random.Next(1, 12));

                screen.Check();
                var after = Wrap(lines, columns);
                var shown = Shown(screen);
                Assert.True(
                    after.Take(shown.Count).Select(row => Text(lines, row)).SequenceEqual(shown),
                    $"{steps}\n{string.Join('\n', shown)}"
                );
                var row = (int)screen.Rows.Live - (int)screen.Rows.First + screen.Screen.Line;
                Assert.True(
                    after[row].IndexOf(place) == screen.Screen.Column,
                    $"{steps}: {place} in {row}, {screen.Screen.Column}"
                );
                // The text below the cursor can be cut, so it is printed again.
                screen.Write(
                    "\ec" + string.Join("\r\n", lines.Select(line => string.Concat(line)))
                );
            }
        }
    }

    /// <summary>
    /// Moves the cursor to a character on the screen and says which one it is; null when none shows.
    /// </summary>
    private static (int, int)? MoveToText(
        SeededRandom random,
        TestScreen screen,
        List<List<(int, int)>> rows
    )
    {
        var first = (int)(screen.Rows.Live - screen.Rows.First);
        var lines = Enumerable
            .Range(0, rows.Count - first)
            .Where(line => rows[first + line].Count > 0)
            .ToArray();
        if (lines.Length == 0)
        {
            return null;
        }
        var line = lines[random.Next(lines.Length)];
        var column = random.Next(rows[first + line].Count);
        screen.Write($"\e[{line + 1};{column + 1}H");
        return rows[first + line][column];
    }

    /// <summary>
    /// The rows the lines take. A cell is the line times 1,000 plus the number of the character,
    /// and 1 for the second half of a wide one.
    /// </summary>
    private static List<List<(int, int)>> Wrap(string[][] lines, int columns)
    {
        var rows = new List<List<(int, int)>>();
        for (var line = 0; line < lines.Length; line++)
        {
            var row = new List<(int, int)>();
            for (var at = 0; at < lines[line].Length; at++)
            {
                var width = lines[line][at][0] >= 0x4E00 ? 2 : 1;
                if (row.Count + width > columns)
                {
                    rows.Add(row);
                    row = [];
                }
                row.Add((line * 1000 + at, 0));
                if (width == 2)
                {
                    row.Add((line * 1000 + at, 1));
                }
            }
            rows.Add(row);
        }
        return rows;
    }

    private static string Text(string[][] lines, List<(int, int)> row) =>
        string.Concat(
            row.Select(cell => cell.Item2 == 1 ? "_" : lines[cell.Item1 / 1000][cell.Item1 % 1000])
        );

    private static List<string> Shown(TestScreen screen)
    {
        List<string> rows =
        [
            .. screen.Kept.Select(row => row.TrimEnd('\\')),
            .. screen.Text.Split('|'),
        ];
        while (rows.Count > 1 && rows[^1] == "")
        {
            rows.RemoveAt(rows.Count - 1);
        }
        return rows;
    }

    /// <summary>What shows after a new size: columns and rows, then the text before and after.</summary>
    [Theory]
    // The text fills the screen: its end stays in place.
    [InlineData("1\r\n2\r\n3\r\n4\r\n5", 5, 2, "4|5", 2, 2)]
    [InlineData("1\r\n2\r\n3\r\n4\r\n5", 5, 4, "2|3|4|5", 4, 2)]
    [InlineData("1\r\n2\r\n3\r\n4\r\n5", 5, 7, "1|2|3|4|5||", 5, 2)]
    [InlineData("1\r\n2\r\nabcdefgh", 10, 3, "1|2|abcdefgh", 3, 9)]
    [InlineData("1\r\n2\r\n3\r\nabcde", 2, 3, "ab|cd|e", 3, 2)]
    // Blank rows below the cursor go first and come back.
    [InlineData("1\r\n2\r\n3\r\n4\r\n5\e[2J\e[Hx", 5, 2, "x|", 1, 2)]
    [InlineData("1\r\n2\r\n3\r\n4\r\n5\e[2J\e[Hx", 5, 1, "x", 1, 2)]
    [InlineData("1\r\n2\r\n3\r\n4\r\n5\e[2J\e[Hx", 5, 5, "x||||", 1, 2)]
    [InlineData("abcdefgh", 4, 3, "abcd|efgh|", 2, 4)]
    // A pending wrap stays, or the cursor follows the text.
    [InlineData("abcde", 5, 2, "abcde|", 1, 5)]
    [InlineData("abcde", 7, 3, "abcde||", 1, 6)]
    [InlineData("abcdef", 6, 3, "abcdef||", 1, 6)]
    // The cursor stays visible, and rows below it can be lost.
    [InlineData("1\r\n2\r\n3\e[H", 5, 2, "1|2", 1, 1)]
    [InlineData("1\r\n2\r\n3\e[2H", 5, 1, "2", 2, 1)]
    // Behind the text the cursor keeps its distance.
    [InlineData("ab\e[1;5H", 9, 3, "ab||", 1, 5)]
    [InlineData("abcd\e[1;5H", 3, 3, "abc|d|", 2, 2)]
    public void The_screen_shows(
        string output,
        int columns,
        int lines,
        string text,
        int line,
        int column
    )
    {
        var screen = new TestScreen(5, 3).Write(output).Resize(columns, lines);

        screen.Check();
        Assert.Equal(text, screen.Text);
        Assert.Equal((Math.Min(line, lines), column), screen.Cursor);
    }

    [Theory]
    [InlineData("abcde", 5, "abcde|X|")]
    [InlineData("abcde", 8, "abcdeX||")]
    [InlineData("abcdefgh", 4, "abcd|efgh|X")]
    [InlineData("abcdefgh", 8, "abcdefgh|X|")]
    public void Text_goes_on_where_it_stopped(string output, int columns, string text)
    {
        var screen = new TestScreen(5, 2).Write(output).Resize(columns, 3).Write("X");

        Assert.Equal(text, screen.Text);
    }

    /// <summary>The cell a wide character leaves free is blank and not wrapped with the text.</summary>
    [Theory]
    [InlineData("zzzzz\e[Habcd漢", "abcd漢_")]
    [InlineData("abcd漢", "abcd漢_")]
    [InlineData("abcde漢", "abcde漢_")]
    [InlineData("zzzzz\e[Habcd漢\e[1;5Hy", "abcdy漢_")]
    [InlineData("abc漢\e[1;5H漢", "abc漢_漢_")]
    [InlineData("zzzzz\e[Habcd漢\e[1;1H\e[P", "bcd")]
    [InlineData("zzzzz\e[Habcd漢\e[1;1H\e[4hy\e[4l", "yabcd漢_")]
    public void The_cell_before_a_wrapped_wide_character(string output, string text)
    {
        var screen = new TestScreen(5, 3).Write(output).Resize(12, 3);

        Assert.Equal(text, screen.Text.Split('|')[0]);
    }

    [Fact]
    public void A_gap_is_made_again_for_each_width()
    {
        var screen = new TestScreen(12, 4).Write("abcd漢字efg");

        Assert.Equal("abcd|漢_字_e|fg|", screen.Resize(5, 4).Text);
        Assert.Equal("abcd漢_字_efg|||", screen.Resize(13, 4).Text);
    }

    [Fact]
    public void One_column_shows_narrow_characters_only()
    {
        var screen = new TestScreen(10, 6).Write("a漢b\r\n漢\r\nc\e[1;2H").Resize(1, 4);

        screen.Check();
        Assert.Equal("a|b||c", screen.Text);
        Assert.Equal((2, 1), screen.Cursor);
        Assert.Equal("ab||c|", screen.Resize(10, 4).Text);
    }

    [Fact]
    public void Colors_links_and_prompts_move_with_their_text()
    {
        var screen = new TestScreen(6, 3);
        screen.Screen.Row.IsPrompt = true;
        screen.Write("\e[41mab\e[m");
        screen.Screen.Style = new CellStyle(0, 0, 0, screen.Links.Add("one"u8));
        screen.Write("cd");
        screen.Screen.Style = new CellStyle(0, 0, 0, screen.Links.Add("two"u8));
        screen.Write("ef");
        screen.Screen.Style = default;
        screen.Write("gh\r\n\e[42mi\e[K\e[m\r\n");
        screen.Write("\r\n").Resize(3, 9);

        Assert.Equal("abc|def|gh|i|||||", screen.Text);
        Assert.Equal(["11*", "***", "...", "222"], Enumerable.Range(0, 4).Select(screen.Colors));
        Assert.Equal("  one", Links(screen, 0));
        Assert.Equal("one two two", Links(screen, 1));
        Assert.Equal(
            [true, false, false, false],
            Enumerable.Range(0, 4).Select(line => screen.Screen.Rows[line].IsPrompt)
        );

        screen.Resize(8, 1);
        Assert.Equal(["abcdefgh", "i", ""], screen.Kept);
        screen.Resize(8, 4);
        Assert.Equal("  one one two two  ", Links(screen, 0));
        Assert.Equal(("11****..", "22222222"), (screen.Colors(0), screen.Colors(1)));
        Assert.True(screen.Screen.Rows[0].IsPrompt);

        static string Links(TestScreen screen, int line)
        {
            var row = screen.Screen.Rows[line];
            return string.Join(
                ' ',
                Enumerable
                    .Range(0, row.Columns)
                    .Select(i => row.StyleAt(i).Link)
                    .Select(link =>
                        link == 0 ? "" : Encoding.ASCII.GetString(screen.Links.Read(link))
                    )
            );
        }
    }

    [Theory]
    [InlineData(20, 3)]
    [InlineData(20, 9)]
    [InlineData(10, 3)]
    [InlineData(40, 9)]
    public void The_saved_cursor_stays_at_its_text(int columns, int lines)
    {
        var screen = new TestScreen(20, 6)
            .Write("1\r\n2\r\n3\r\n4\r\n5\r\n6\r\n7\r\n8\r\n$ \e[?1049h\e[3;3H")
            .Resize(columns, lines)
            .Write("\e[?1049lnext");

        Assert.EndsWith("7|8|$ next", screen.Text.TrimEnd('|'), StringComparison.Ordinal);
        Assert.Equal("1", screen.Kept.Concat(screen.Text.Split('|')).First());
    }

    [Fact]
    public void A_saved_cursor_loses_its_pending_wrap()
    {
        var screen = new TestScreen(5, 6).Write("1\r\n2\r\n3\r\n4\r\n5\r\nabcde\e7").Resize(5, 2);

        Assert.Equal("5|abcdX", screen.Write("\e8X").Text);
    }

    [Fact]
    public void A_cursor_never_saved_stays_at_the_first_position()
    {
        var screen = new TestScreen(5, 2).Write("1\r\n2\r\n3\r\n4").Resize(6, 4).Write("\e8x");

        Assert.Equal("x|2|3|4", screen.Text);
    }

    [Fact]
    public void The_alternate_screen_is_cut_and_extended()
    {
        var screen = new TestScreen(6, 3).Write("m\e[?1049habcd漢\e[44mx\r\n\e[Kcde\r\nf");

        Assert.Equal("cde|f", screen.Resize(5, 2).Text);
        Assert.Equal((2, 2), screen.Cursor);
        Assert.Equal("cde|f||", screen.Resize(8, 4).Text);
        Assert.Equal("44444444", screen.Colors(0).Replace('*', '4'));
        Assert.Equal("m|||", screen.Write("\e[?1049l").Text);
    }

    [Theory]
    [InlineData(4, 3, "abcd|x|")]
    [InlineData(6, 3, "abcdx||")]
    [InlineData(3, 3, "abc|x|")]
    public void Text_on_the_alternate_screen_goes_on_after_a_full_row(
        int columns,
        int lines,
        string text
    ) =>
        Assert.Equal(
            text,
            new TestScreen(4, 2).Write("\e[?47habcd").Resize(columns, lines).Write("x").Text
        );

    [Fact]
    public void A_wide_character_on_the_edge_of_a_cut_is_blanked()
    {
        var screen = new TestScreen(6, 1).Write("\e[?47habcd漢").Resize(5, 1);

        screen.Check();
        Assert.Equal("abcd", screen.Text);
        Assert.Equal("", screen.Wrapped);
    }

    [Fact]
    public void Margins_go_and_the_tab_stops_stay()
    {
        var screen = new TestScreen(20, 5).Write("\e[2;3r\e[?69h\e[3;9s\e[?6h\e[1;4H\eH");

        screen.Resize(30, 6);

        Assert.Equal(
            (0, 5, 0, 29),
            screen.Screen.Margins switch
            {
                var (t, b, l, r) => (t, b, l, r),
            }
        );
        screen.Write("\e[1;1H\t");
        Assert.Equal((1, 6), screen.Cursor);
        Assert.Equal((1, 25), screen.Write("\t\t\t").Cursor);
        Assert.Equal(
            (1, 30),
            new TestScreen(20, 1).Write("\e[3g").Resize(30, 1).Write("\t").Cursor
        );
    }

    /// <summary>A height of the same width keeps the numbers, which a selection holds.</summary>
    [Fact]
    public void A_new_height_keeps_the_row_numbers_and_a_new_width_uses_none_again()
    {
        var screen = new TestScreen(5, 3).Write("0\r\n1\r\n2\r\n3\r\n4");
        foreach (var lines in new[] { 1, 5, 2, 9, 3 })
        {
            screen.Resize(5, lines);
            Assert.Equal(0, screen.Rows.First);
            Assert.Equal(5 - Math.Min(5, lines), screen.Rows.Live);
        }
        var end = screen.Rows.End;

        screen.Resize(6, 3);

        Assert.Equal(end, screen.Rows.First);
        Assert.Equal(["0", "1"], screen.Kept);
    }

    [Fact]
    public void A_colored_row_without_text_is_part_of_the_text()
    {
        var screen = new TestScreen(10, 5).Write("1\r\n2\r\n3\e[5H");
        screen.Screen.Style = new CellStyle(0, 7, 0, 0);
        screen.Write("\e[K\e[3H").Resize(10, 3);

        Assert.Equal(("3||", (1, 1)), (screen.Text, screen.Cursor));
        Assert.Equal(7u, screen.Screen.Rows[2].StyleAt(9).Background);
    }

    /// <summary>The next row can be blank and the wrapped one still say that it goes on.</summary>
    [Fact]
    public void A_wrapped_row_at_the_end_is_not_lost()
    {
        var screen = new TestScreen(4, 3).Write("abcde\e[2;1H\e[X\e[H");
        screen.Screen.Rows[0].Wrapped = true;

        Assert.Equal("ab|cd|", screen.Resize(2, 3).Text);
        Assert.Equal("0", screen.Wrapped);
    }

    [Fact]
    public void The_last_row_does_not_go_on_when_the_rest_is_cut()
    {
        var screen = new TestScreen(4, 3).Write("abcdefghij\e[H").Resize(4, 1);

        Assert.Equal(("abcd", ""), (screen.Text, screen.Wrapped));
    }

    [Fact]
    public void A_row_of_the_alternate_screen_goes_on_only_at_the_same_width()
    {
        Assert.Equal("0", new TestScreen(4, 3).Write("\e[?47habcde").Resize(4, 4).Wrapped);
        Assert.Equal("", new TestScreen(4, 3).Write("\e[?47habcde").Resize(5, 3).Wrapped);
    }

    [Fact]
    public void A_cursor_behind_the_text_stops_at_the_last_column()
    {
        var screen = new TestScreen(10, 2).Write("ab\e[5G").Resize(4, 2);

        Assert.Equal((1, 4), screen.Cursor);
        Assert.Equal("ab x|", screen.Write("x").Text);
    }

    /// <summary>The flag belongs to the row where its text starts, not to the full one before.</summary>
    [Fact]
    public void A_prompt_in_the_middle_of_a_text_keeps_its_place()
    {
        var screen = new TestScreen(10, 5).Write("0123456789ab");
        screen.Screen.Rows[1].IsPrompt = true;

        screen.Resize(5, 5);

        Assert.Equal(
            [false, false, true, false, false],
            Enumerable.Range(0, 5).Select(line => screen.Screen.Rows[line].IsPrompt)
        );
    }

    [Fact]
    public void A_mark_or_repeat_after_a_resize_has_no_character()
    {
        var screen = new TestScreen(3, 2).Write("abcd").Resize(4, 2).Write("\u0301");
        Assert.Equal("abcd|", screen.Text);

        Assert.Equal("x|", new TestScreen(3, 2).Write("x\e[2").Resize(1, 2).Write("b").Text);
    }
}
