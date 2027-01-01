using System.Globalization;
using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Compares <see cref="Row"/> with plain arrays that hold every cell.</summary>
public sealed class RowTests
{
    private static readonly CellStyle[] _styles =
    [
        default,
        default,
        new(0, 1 << 24, 0, 0),
        new(1 << 24 | 3, 1 << 24 | 2, 5, 7),
    ];

    [Fact]
    public void Appended_cells_without_a_style_get_the_default_one()
    {
        var (styled, plain, row) = (new Row(9), new Row(9), new Row(9));
        styled.Write(0, "123456789"u8, new CellStyle(1, 2, 3, 0));
        plain.Write(0, "123456789"u8, default);
        row.Append(styled, 0, 9);
        row.Fill(default);

        row.Append(styled, 0, 2);
        row.Append(plain, 0, 5);

        Assert.Equal(3u, row.StyleAt(1).Attributes);
        Assert.All(Enumerable.Range(2, 5), column => Assert.True(row.StyleAt(column).IsDefault));
    }

    [Fact]
    public void Random_changes_give_the_cells_of_a_plain_array()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var round = 0; round < 3000; round++)
        {
            var columns = random.Next(1, random.Next(4) == 0 ? 60 : 12);
            var rows = new[] { new Row(columns), new Row(columns) };
            var plain = new[] { new Plain(columns), new Plain(columns) };
            var steps = new StringBuilder($"seed {TestSettings.FuzzSeed}, {columns} columns");
            for (var step = 0; step < 25; step++)
            {
                var which = random.Next(2);
                steps.Append('\n').Append(which).Append(' ');
                Change(random, rows, plain, which, steps);
                for (var i = 0; i < 2; i++)
                {
                    if (plain[i].Difference(rows[i]) is { } difference)
                    {
                        Assert.Fail($"{difference}\n{steps}");
                    }
                }
            }
        }
    }

    private static void Change(
        SeededRandom random,
        Row[] rows,
        Plain[] plain,
        int which,
        StringBuilder steps
    )
    {
        var (row, expected) = (rows[which], plain[which]);
        var columns = row.Columns;
        var from = random.Next(columns);
        var to = random.Next(3) == 0 ? columns : random.Next(from, columns) + 1;
        var count = random.Next(1, to - from + 1);
        var style = _styles[random.Next(_styles.Length)];
        var kind = random.Next(9);
        steps.Append(
            CultureInfo.InvariantCulture,
            $"kind {kind} from {from} to {to} count {count} {style}"
        );
        switch (kind)
        {
            case 0:
                row.Fill(style);
                expected.Fill(style, CellText.Blank);
                break;
            case 1:
                row.Fill(style, 'E' | CellText.NarrowText);
                expected.Fill(style, 'E' | CellText.NarrowText);
                break;
            case 2:
                var text = Enumerable.Range(0, to - from).Select(i => (byte)('a' + i % 26));
                row.Write(from, [.. text], style);
                expected.Write(from, [.. text.Select(c => c | CellText.NarrowText)], style);
                break;
            case 3 when from + 1 < columns:
                row.Write(from, 0x6F22, 2, style);
                expected.Write(from, [0x6F22 | CellText.WideText, CellText.SecondText], style);
                break;
            case 4:
                row.Write(from, 0xE9, 1, style);
                expected.Write(from, [0xE9 | CellText.NarrowText], style);
                break;
            case 5:
                row.Erase(from, to, style);
                expected.Erase(from, to, style);
                expected.Wrapped &= to < columns;
                break;
            case 6:
                row.Insert(from, to, count, style);
                expected.Insert(from, to, count, style);
                break;
            case 7:
                row.Delete(from, to, count, style);
                expected.Delete(from, to, count, style);
                expected.Wrapped &= to < columns;
                break;
            case 8:
                foreach (var i in new[] { 0, 1 })
                {
                    rows[i].Split(from, style);
                    rows[i].Split(to, style);
                    plain[i].Split(from, style);
                    plain[i].Split(to, style);
                }
                row.Copy(rows[1 - which], from, to);
                expected.Copy(plain[1 - which], from, to);
                break;
        }
        row.Wrapped = expected.Wrapped = expected.Wrapped || random.Next(4) == 0;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(40)]
    public void Text_of_any_length_is_stored_and_nothing_beside_it(int length)
    {
        var row = new Row(50);
        var text = Enumerable.Range(0, length).Select(i => (byte)(' ' + i)).ToArray();

        row.Write(3, text, default);

        for (var column = 0; column < 50; column++)
        {
            var expected =
                column >= 3 && column < 3 + length
                    ? text[column - 3] | CellText.NarrowText
                    : CellText.Blank;
            Assert.Equal(expected, row.TextAt(column));
        }
    }

    /// <summary>A row edited in the middle must not keep cells it does not need.</summary>
    [Fact]
    public void Blanks_at_the_end_are_not_stored()
    {
        var style = new CellStyle(0, 1 << 24, 0, 0);
        var row = new Row(100);
        row.Write(0, "abc"u8, default);
        Assert.Equal(3, row.Used);

        row.Delete(1, 100, 1, default);
        Assert.Equal(2, row.Used);
        row.Insert(1, 100, 2, default);
        Assert.Equal(4, row.Used);
        row.Delete(0, 100, 3, style);
        Assert.Equal(97, row.Used);
        row.Erase(1, 100, style);
        Assert.Equal((1, "ac"[1] | CellText.NarrowText), (row.Used, row.TextAt(0)));
        row.Delete(0, 100, 1, style);
        Assert.Equal((0, false), (row.Used, row.IsStyled));
        Assert.Equal(style, row.StyleAt(99));
    }

    private sealed class Plain(int columns)
    {
        private readonly uint[] _text = new uint[columns];
        private readonly CellStyle[] _style = new CellStyle[columns];

        internal bool Wrapped { get; set; }

        internal string? Difference(Row row)
        {
            for (var column = 0; column < columns; column++)
            {
                var expected = (_text[column], _style[column]);
                var actual = (row.TextAt(column), row.StyleAt(column));
                if (expected != actual)
                {
                    return $"column {column}: {actual}, expected {expected}";
                }
            }
            return row.Wrapped == Wrapped ? null : $"wrapped is {row.Wrapped}";
        }

        internal void Fill(CellStyle style, uint text)
        {
            Array.Fill(_text, text);
            Array.Fill(_style, style);
            Wrapped = false;
        }

        internal void Write(int column, uint[] text, CellStyle style)
        {
            Split(column, style.Erased);
            Split(column + text.Length, style.Erased);
            for (var i = 0; i < text.Length; i++)
            {
                (_text[column + i], _style[column + i]) = (text[i], style);
            }
        }

        internal void Erase(int from, int to, CellStyle style)
        {
            Split(from, style);
            Split(to, style);
            Blank(from, to, style);
        }

        internal void Insert(int at, int end, int count, CellStyle style)
        {
            Split(at, style);
            Split(end, style);
            Split(end - count, style);
            for (var column = end - 1; column >= at + count; column--)
            {
                (_text[column], _style[column]) = (_text[column - count], _style[column - count]);
            }
            Blank(at, at + count, style);
        }

        internal void Delete(int at, int end, int count, CellStyle style)
        {
            Split(at, style);
            Split(end, style);
            Split(at + count, style);
            for (var column = at; column < end - count; column++)
            {
                (_text[column], _style[column]) = (_text[column + count], _style[column + count]);
            }
            Blank(end - count, end, style);
        }

        internal void Copy(Plain source, int from, int to)
        {
            for (var column = from; column < to; column++)
            {
                (_text[column], _style[column]) = (source._text[column], source._style[column]);
            }
        }

        internal void Split(int column, CellStyle style)
        {
            if (column < columns && _text[column] == CellText.SecondText)
            {
                Blank(column - 1, column + 1, style);
            }
        }

        private void Blank(int from, int to, CellStyle style)
        {
            for (var column = from; column < to; column++)
            {
                (_text[column], _style[column]) = (CellText.Blank, style);
            }
        }
    }
}
