using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;
using static System.FormattableString;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Makes pictures and looks at those a terminal holds.</summary>
internal static class PictureCheck
{
    /// <summary>
    /// A picture of one color that fills whole cells of <see cref="CellPixels.Standard"/>. It takes no tile.
    /// </summary>
    internal static string Filled(int columns, int rows, int red = 100) =>
        Invariant($"\eP;;q#0;2;{red};0;0\"1;1;{columns * 10};{rows * 20}?\e\\");

    /// <summary>
    /// A picture with a painted pixel at the top left of each cell and nothing else.
    /// </summary>
    internal static string Dots(int columns, int rows)
    {
        var data = new StringBuilder("\eP;1q#1;2;0;0;100#1");
        // The least common multiple of a band and a cell is 60 rows.
        for (var band = 0; band < rows * 20 / 6 + 1; band++)
        {
            var row = (band * 6 + 19) / 20;
            var line = row * 20 - band * 6;
            if (line < 6 && row < rows)
            {
                var sixel = (char)('?' + (1 << line));
                data.Append(string.Concat(Enumerable.Repeat($"{sixel}!9?", columns)));
            }
            data.Append('-');
        }
        return data + "\e\\";
    }

    /// <summary>
    /// The pictures of a row: the first and last column, the number and the first cell in the picture of
    /// each run, such as <c>4-7=1[0,2]</c>.
    /// </summary>
    internal static string Places(Row row)
    {
        var places = new List<string>();
        for (var from = 0; from < row.Columns; )
        {
            var part = row.PartAt(from);
            var end = from + 1;
            while (
                end < row.Columns
                && row.PartAt(end) == part with { Column = (ushort)(part.Column + end - from) }
            )
            {
                end++;
            }
            if (part.Picture == 0)
            {
                from++;
                continue;
            }
            places.Add($"{from}-{end - 1}={part.Picture}[{part.Column},{part.Row}]");
            from = end;
        }
        return string.Join(',', places);
    }

    /// <summary>All pixels of a picture.</summary>
    internal static uint[] Pixels(TerminalPicture picture)
    {
        var pixels = new uint[picture.Width * picture.Height];
        picture.CopyTo(pixels);
        return pixels;
    }

    /// <summary>
    /// Fails when the marks of the cells are not those of the places, or when two places overlap.
    /// </summary>
    internal static void Check(TerminalFrame frame)
    {
        var count = new int[frame.Cells.Length];
        foreach (var place in frame.Pictures)
        {
            for (var cell = 0; cell < place.Columns * place.Rows; cell++)
            {
                var row = place.Row + cell / place.Columns;
                count[row * frame.Size.Columns + place.Column + cell % place.Columns]++;
            }
        }
        for (var i = 0; i < count.Length; i++)
        {
            var cell = frame.Cells.Span[i];
            var isMarked = cell.Style.HasFlag(TerminalStyle.Picture);
            Assert.Equal(isMarked ? 1 : 0, count[i]);
            Assert.True(
                !isMarked || cell is { Text: null, Width: 1, Link: 0 },
                "Text in a picture"
            );
        }
    }

    /// <summary>
    /// Counts all parts again and fails when the store has another count, keeps a picture nothing shows,
    /// or is over a limit.
    /// </summary>
    internal static void Check(Screen screen)
    {
        var store = screen.Pictures!;
        var cells = new Dictionary<uint, int>();
        var runs = new Dictionary<uint, int>();
        foreach (var rows in new[] { screen.MainRows, screen.AlternateRows })
        {
            for (var line = 0; line < rows?.Lines; line++)
            {
                var row = rows[line];
                Assert.True(row.Pictures is null or { Count: > 0 }, "An empty row of pictures");
                if (row.Pictures is not { } pictures)
                {
                    continue;
                }
                var count = 0;
                foreach (var part in pictures.Parts)
                {
                    if (part.Picture != 0)
                    {
                        count++;
                        cells[part.Picture] = cells.GetValueOrDefault(part.Picture) + 1;
                    }
                }
                Assert.Equal(count, pictures.Count);
            }
        }
        // Without a picture there is nothing to count, and most screens have none.
        var scrollback = screen.Scrollback;
        for (var number = scrollback.First; store.Count > 0 && number < scrollback.End; number++)
        {
            var area = PackedRow.PictureArea(scrollback.PageOf(number)[number]);
            for (var run = 0; !area.IsEmpty && run < area[0]; run++)
            {
                var picture = PictureRuns.Picture(area, run);
                runs[picture] = runs.GetValueOrDefault(picture) + 1;
            }
        }
        foreach (var picture in store.Pictures)
        {
            Assert.Equal(cells.GetValueOrDefault(picture.Number), picture.Cells);
            Assert.Equal(runs.GetValueOrDefault(picture.Number), picture.Runs);
            Assert.False(picture.IsUnused, "A picture that nothing shows");
        }
        Assert.Equal(store.Pictures.Any(picture => picture.Runs > 0), store.HasRuns);
        Assert.InRange(store.Pictures.Sum(picture => picture.Pixels.Bytes), 0, store.Bytes);
        Assert.InRange(store.Bytes, 0, PictureStore.MostBytes);
        Assert.InRange(store.Count, 0, PictureStore.Most);
    }
}
