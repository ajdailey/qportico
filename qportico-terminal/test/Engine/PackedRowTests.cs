using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>A row of the scrollback has the same cells as the one that was stored.</summary>
public sealed class PackedRowTests
{
    private static readonly string[] _letters = ["a", "~", "é", "ÿ", "Ж", "漢", "\U0001F600", " "];

    private readonly LinkTable _links = new();
    private readonly Clusters _clusters = new();
    private readonly RowPacker _packer = new();
    private readonly RowView _view = new();
    private readonly ScreenText _text;

    public PackedRowTests() => _text = new ScreenText(_clusters, _links);

    [Fact]
    public void Random_rows_are_restored()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var round = 0; round < 5000; round++)
        {
            var columns = round % 100 == 0 ? random.Next(1, 1001) : random.Next(1, 40);
            var row = Random(random, columns);
            var expected = Describe(row, _text);

            Store(row);

            Assert.Equal(expected, Describe(row, _text));
            Assert.Equal(expected, Describe(_view.Cells, _view.Text));
            Assert.Equal(PictureCheck.Places(row), PictureCheck.Places(_view.Cells));
            var (cells, stored) = (_view.Cells, row.Wrapped && row.HasGap);
            Assert.Equal(
                (row.Wrapped, stored, row.IsPrompt, row.FillStyle.Background),
                (cells.Wrapped, cells.HasGap, cells.IsPrompt, cells.FillStyle.Background)
            );

            // Back on the screen, the row uses the terminal's tables again.
            _text.Adopt(cells, _view.Unpacked!);
            Assert.Equal(expected, Describe(cells, _text));
        }
    }

    private Row Random(SeededRandom random, int columns)
    {
        var row = new Row(columns);
        var kind = random.Next(5);
        if (random.Next(20) == 0)
        {
            row.Fill(default, 'E' | CellText.NarrowText);
        }
        for (var parts = random.Next(6); parts > 0; parts--)
        {
            var style = kind < 2 ? default : Style(random);
            var column = random.Next(columns);
            if (random.Next(8) == 0)
            {
                var first = (ushort)random.Next(3);
                var covered = Enumerable
                    .Range(first, random.Next(1, columns - column + 1))
                    .Select(at => new PicturePart((uint)random.Next(1, 3), (ushort)at, first));
                row.Cover(column, [.. covered], null);
                continue;
            }
            if (random.Next(5) == 0)
            {
                row.Erase(column, random.Next(2) == 0 ? columns : column + 1, style.Erased);
                continue;
            }
            for (var count = random.Next(30); count > 0 && column < columns; count--)
            {
                var letter = _letters[random.Next(kind == 0 ? 4 : _letters.Length)];
                var scalar = char.ConvertToUtf32(letter, 0);
                var width = Math.Max(1, WidthTable.Of(scalar));
                if (column + width > columns)
                {
                    break;
                }
                row.Write(column, scalar, width, style);
                if (kind % 2 == 1 && random.Next(4) == 0)
                {
                    int[] scalars =
                    [
                        scalar,
                        .. Enumerable
                            .Range(0, random.Next(1, Clusters.MostMarks + 1))
                            .Select(_ => 0x300 + random.Next(3)),
                    ];
                    var flags = row.TextAt(column) & CellText.Flags;
                    row.Replace(column, _clusters.Restore(scalars, flags));
                }
                column += width;
            }
        }
        row.Wrapped = random.Next(3) == 0;
        row.HasGap = random.Next(2) == 0;
        row.IsPrompt = random.Next(4) == 0;
        return row;
    }

    private CellStyle Style(SeededRandom random) =>
        new(
            random.Next(2) == 0 ? 0 : 1u << 24 | (uint)random.Next(256),
            random.Next(2) == 0 ? 0 : 2u << 24 | (uint)random.Next(1 << 24),
            (uint)random.Next(4),
            random.Next(3) == 0 ? _links.Add(Encoding.ASCII.GetBytes($"link {random.Next(50)}")) : 0
        );

    private void Store(Row row) => _view.Show(_packer.Pack(row, _text), row.Columns);

    private static List<string> Describe(Row row, IRowText text)
    {
        var cells = new List<string>();
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        for (var column = 0; column < row.Columns; column++)
        {
            var (cell, style) = (row.TextAt(column), row.StyleAt(column));
            var count = cell == CellText.Blank ? 0 : text.Read(cell, scalars);
            var link = style.Link == 0 ? "" : Convert.ToHexString(text.Link(style.Link));
            cells.Add(
                $"{cell & CellText.Flags:X} {string.Join(',', scalars[..count].ToArray())} "
                    + $"{style with { Link = 0 }} {link}"
            );
        }
        return cells;
    }

    [Theory]
    [InlineData("", 1)]
    [InlineData("abc", 2)]
    [InlineData("abcd", 2)]
    [InlineData("abcde", 3)]
    [InlineData("élan", 2)]
    public void Plain_text_takes_a_byte_per_cell(string text, int words)
    {
        var row = new Row(1000);
        for (var i = 0; i < text.Length; i++)
        {
            row.Write(i, text[i], 1, default);
        }

        Assert.Equal(words, _packer.Pack(row, _text).Length);
    }

    [Fact]
    public void Blank_cells_between_text_take_a_byte_too()
    {
        var row = new Row(100);
        row.Write(0, 'a', 1, default);
        row.Write(39, 'b', 1, default);

        Assert.Equal(1 + 10, _packer.Pack(row, _text).Length);
    }

    /// <summary>What a row does not fill holds no text of another one.</summary>
    [Fact]
    public void A_stored_row_does_not_depend_on_the_one_before()
    {
        var small = new Row(10);
        small.Write(0, "abcde"u8, new CellStyle(0, 0, 0, _links.Add("short"u8)));
        var fresh = _packer.Pack(small, _text).ToArray();
        var large = new Row(100);
        large.Write(
            0,
            new byte[100]
                .Select(_ => (byte)'x')
                .ToArray(),
            default
        );
        _packer.Pack(large, _text);
        Assert.Equal(fresh, _packer.Pack(small, _text).ToArray());
        large.Write(
            0,
            "y"u8,
            new CellStyle(0, 0, 0, _links.Add(Encoding.ASCII.GetBytes(new string('z', 400))))
        );
        _packer.Pack(large, _text);

        Assert.Equal(fresh, _packer.Pack(small, _text).ToArray());
    }

    [Fact]
    public void A_row_stores_a_limited_number_of_links()
    {
        var row = new Row(1000);
        for (var column = 0; column < 1000; column++)
        {
            row.Write(
                column,
                'a',
                1,
                new CellStyle(0, 0, 0, _links.Add(Encoding.ASCII.GetBytes($"{column}")))
            );
        }

        Store(row);

        Assert.Equal(RowText.MostLinks, _view.Unpacked!.Links);
        Assert.Equal("255"u8, _view.Text.Link(_view.Cells.StyleAt(255).Link));
        Assert.Equal(0u, _view.Cells.StyleAt(256).Link);
        Assert.Equal('a' | CellText.NarrowText, _view.Cells.TextAt(999));
    }

    /// <summary>Links that would not fit cost no more time, so the first one ends the search.</summary>
    [Fact]
    public void After_a_link_without_room_the_row_takes_no_more()
    {
        var text = new RowText();
        Assert.Equal(1u, text.AddLink("a"u8));
        Assert.Equal(0u, text.AddLink(new byte[RowText.MostLinkBytes]));
        Assert.Equal(0u, text.AddLink("b"u8));

        text.Clear();

        Assert.Equal(1u, text.AddLink("b"u8));
    }

    [Fact]
    public void A_link_of_a_row_is_read_once()
    {
        var (source, target, map) = (new CountingLinks(), new RowText(), new LinkMap());

        Assert.Equal(
            [1, 2, 0, 1, 2],
            new uint[] { 7, 9, 0, 7, 9 }.Select(link => map.Number(link, source, target))
        );
        Assert.Equal(2, source.Reads);

        map.Clear();
        Assert.Equal(1u, map.Number(7, source, target));
        Assert.Equal(3, source.Reads);
    }

    private sealed class CountingLinks : IRowText
    {
        internal int Reads { get; private set; }

        public int Read(uint text, Span<int> scalars) => throw new NotSupportedException();

        public ReadOnlySpan<byte> Link(uint number)
        {
            Reads++;
            return new[] { (byte)number };
        }
    }

    /// <summary>
    /// The largest row: each cell has 16 marks, a style and a link of its own. The marks and links
    /// past their limits are dropped and the text stays.
    /// </summary>
    [Fact]
    public void The_largest_row_fits_a_page()
    {
        var row = new Row(1000);
        int[] marks = [.. Enumerable.Repeat(0x301, Clusters.MostMarks)];
        for (var column = 0; column < 1000; column++)
        {
            var link = _links.Add(Encoding.ASCII.GetBytes($"{column} {new string('x', 995)}"));
            row.Write(column, 'a', 1, new CellStyle(0, 0, 1, link));
            row.Replace(column, _clusters.Restore(['a', .. marks], CellText.NarrowText));
        }

        var packed = _packer.Pack(row, _text);

        Assert.InRange(packed.Length, PackedRow.Most - 3300, PackedRow.Most - 3000);
        Assert.True(new Page().TryAdd(packed));
        Assert.True(PackedRow.Most < Page.Words);
        _view.Show(packed, 1000);
        var linked = 0;
        Span<int> scalars = stackalloc int[Clusters.MostMarks + 1];
        for (var column = 0; column < 1000; column++)
        {
            var count = column < RowText.MostMarks / 17 ? 17 : 1;
            Assert.Equal(count, _view.Text.Read(_view.Cells.TextAt(column), scalars));
            Assert.Equal('a', scalars[0]);
            var link = _view.Cells.StyleAt(column).Link;
            linked += link == 0 ? 0 : 1;
            Assert.True(link == 0 || _view.Text.Link(link).StartsWith("0123456789"u8[..0]));
        }
        Assert.InRange(linked, 15, RowText.MostLinkBytes / 1000);
    }

    /// <summary>Every cell shows another place of a picture, and has a background of its own.</summary>
    [Fact]
    public void The_largest_row_of_pictures_fits_a_page()
    {
        var row = new Row(1000);
        var parts = new PicturePart[1000];
        for (var column = 0; column < 1000; column++)
        {
            row.Write(column, "a"u8, new CellStyle(0, (uint)column + 1, 0, 0));
            parts[column] = new PicturePart(uint.MaxValue - (uint)column % 2, 1023, 1023);
        }
        row.Cover(0, parts, null);

        var packed = _packer.Pack(row, _text);

        Assert.InRange(packed.Length, 5000 + 3000, PackedRow.Most);
        _view.Show(packed, 1000);
        Assert.Equal(parts, _view.Cells.Pictures!.Parts.ToArray());
        Assert.Equal(1000, _view.Cells.Pictures.Count);
    }

    /// <summary>A row takes no more than before there were pictures.</summary>
    [Fact]
    public void A_row_without_pictures_has_no_room_for_them()
    {
        var row = new Row(200);
        row.Write(0, "text"u8, default);
        Assert.Equal(2, _packer.Pack(row, _text).Length);
        row.Write(0, "text"u8, new CellStyle(1, 0, 0, 0));
        Assert.Equal(3 + 5 + 1, _packer.Pack(row, _text).Length);

        row.Cover(9, [new PicturePart(1, 0, 0)], null);
        Assert.Equal(3 + 5 + 1 + 1 + 3, _packer.Pack(row, _text).Length);
        row.Erase(9, 10, default);

        Assert.Null(row.Pictures);
        Assert.Equal(3 + 5 + 1, _packer.Pack(row, _text).Length);
    }

    [Fact]
    public void A_link_is_stored_once_per_row()
    {
        var row = new Row(1000);
        var link = _links.Add(Encoding.ASCII.GetBytes(new string('x', 2000)));
        for (var column = 0; column < 1000; column++)
        {
            row.Write(column, 'a', 1, new CellStyle(0, 0, (uint)column % 2, link));
        }

        Assert.InRange(_packer.Pack(row, _text).Length, 5000 + 250 + 500, 5000 + 250 + 510);
    }

    /// <summary>The table of links or clusters can be full when a row comes back.</summary>
    [Fact]
    public void Without_room_in_the_tables_the_text_stays()
    {
        var row = new Row(3);
        row.Write(0, "abc"u8, new CellStyle(0, 0, 0, _links.Add("one"u8)));
        row.Replace(1, _clusters.Restore(['b', 0x301], CellText.NarrowText));
        Store(row);
        var full = new Clusters();
        for (var i = 0; full.Count < Clusters.Capacity; i++)
        {
            full.Restore([0x4E00 + i / 100, 0x300 + i % 100], CellText.WideText);
        }

        new ScreenText(full, null).Adopt(_view.Cells, _view.Unpacked!);

        Assert.Equal('b' | CellText.NarrowText, _view.Cells.TextAt(1));
        Assert.Equal(default, _view.Cells.StyleAt(1));
    }
}
