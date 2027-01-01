using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using QPortico.Core.Terminal;
using QPortico.Core.Util.Os;
using QPortico.Ui.Terminal;
using static QPortico.Core.Terminal.TerminalStyle;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>The shapes and colors of underlines, as numbers and as painted pixels.</summary>
public sealed class UnderlinePaintTests : IDisposable
{
    private static readonly TerminalStyle[] _shapes =
    [
        DoubleUnderline,
        CurlyUnderline,
        DottedUnderline,
        DashedUnderline,
    ];

    private readonly TerminalFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    /// <summary>All sizes of the setting at all scales of the systems.</summary>
    [AvaloniaFact]
    public void Each_shape_is_in_the_cell_at_every_size_and_scale()
    {
        foreach (var scaling in new[] { 1, 1.25, 1.5, 1.75, 2, 2.5, 3 })
        {
            for (var size = 4; size <= 72; size++)
            {
                var font = new CellFont(OsTraits.Current.TerminalFonts, size, scaling);
                Check(
                    font.PixelWidth,
                    font.PixelHeight,
                    (int)Math.Round(font.UnderlineTop * scaling),
                    font.PixelLine
                );
            }
        }
    }

    /// <summary>A font can leave no room below its letters, or have a cell of one pixel.</summary>
    [AvaloniaTheory]
    [InlineData(1, 1, 0, 1)]
    [InlineData(1, 2, 1, 1)]
    [InlineData(2, 3, 2, 1)]
    [InlineData(5, 6, 5, 1)]
    [InlineData(40, 9, 4, 5)]
    [InlineData(40, 5, 0, 5)]
    public void Each_shape_is_in_a_cell_without_room(int width, int height, int top, int line) =>
        Check(width, height, top, line);

    private static void Check(int width, int height, int top, int line)
    {
        var cell = new PixelRect(0, 0, width, height);
        var different = new HashSet<string>();
        foreach (var shape in _shapes)
        {
            var boxes = UnderlinePainter.Boxes(shape, width, height, top, line);
            var pixels = new HashSet<(int, int)>();
            foreach (var box in boxes)
            {
                Assert.True(box is { Width: > 0, Height: > 0 }, $"{shape} {box}");
                Assert.Equal(box, box.Intersect(cell));
                for (var i = 0; i < box.Width * box.Height; i++)
                {
                    Assert.True(pixels.Add((box.X + (i % box.Width), box.Y + (i / box.Width))));
                }
            }
            Assert.NotEmpty(pixels);
            different.Add(string.Join(' ', pixels.Order()));
        }
        if (width >= 4 && height - top >= 2 * line && height >= 6 * line)
        {
            Assert.Equal(_shapes.Length, different.Count);
        }
    }

    /// <summary>Whole pixels only: each one has the color of the line or of the paper, over any number of cells.</summary>
    [AvaloniaTheory]
    [InlineData(1, 1)]
    [InlineData(1.25, 7)]
    [InlineData(1.5, 13)]
    [InlineData(2, 16)]
    public void The_painted_pixels_are_those_of_the_shape(double scaling, int columns)
    {
        _fixture.Window.SetRenderScaling(scaling);
        foreach (var shape in _shapes)
        {
            var frame = Frames.Of(_fixture.Input.Size) with { LineColors = [Frames.Red] };
            for (var column = 0; column < columns; column++)
            {
                frame = frame.With(column + 1, 1, cell =>
                    cell with
                    {
                        Style = Underline | shape,
                        LineColor = 1,
                    }
                );
            }
            var pixels = _fixture.Paint(frame);
            var font = _fixture.Font;
            Assert.Equal(scaling, font.Scaling);
            var boxes = UnderlinePainter.Boxes(
                shape,
                font.PixelWidth,
                font.PixelHeight,
                (int)Math.Round(font.UnderlineTop * scaling),
                font.PixelLine
            );
            for (var column = 0; column < columns + 2; column++)
            {
                for (var row = 0; row < 3; row++)
                {
                    var isIn = row == 1 && column >= 1 && column <= columns;
                    for (var i = 0; i < font.PixelWidth * font.PixelHeight; i++)
                    {
                        var (x, y) = (i % font.PixelWidth, i / font.PixelWidth);
                        var isInk =
                            isIn && boxes.Any(box => box.ContainsExclusive(new PixelPoint(x, y)));
                        Assert.True(
                            pixels.At(column, row, x, y) == (isInk ? Frames.Red : Frames.Paper),
                            $"{shape} cell {column},{row} pixel {x},{y}: {pixels.At(column, row, x, y)}"
                        );
                    }
                }
            }
        }
    }

    [AvaloniaFact]
    public void A_line_has_the_color_of_its_text_or_its_own()
    {
        var blue = new Rgb(0x0000ff);
        var frame = Frames.Of(_fixture.Input.Size) with { LineColors = [Frames.Red, blue] };
        for (var column = 0; column < 4; column++)
        {
            frame = frame.With(column, 0, cell =>
                cell with
                {
                    Style = Underline,
                    LineColor = (ushort)(column % 3),
                    Selected = column == 3,
                }
            );
        }

        var pixels = _fixture.Paint(frame);

        var top = (int)Math.Round(_fixture.Font.UnderlineTop * _fixture.Font.Scaling);
        Assert.Equal(
            [Frames.Text, Frames.Red, blue, TerminalFixture.Look.SelectionText],
            Enumerable.Range(0, 4).Select(column => pixels.At(column, 0, 0, top))
        );
    }

    /// <summary>The background is the program's, so the rule for its text holds for the line.</summary>
    [AvaloniaFact]
    public void A_line_on_a_background_of_its_own_stays_readable()
    {
        var gray = new Rgb(0x808080);
        var frame = Frames.Of(_fixture.Input.Size) with
        {
            LineColors = [new Rgb(0x707070), Frames.Red],
        };
        var cache = new Dictionary<CellColors, Rgb>();
        var cell = new TerminalCell("x", 1, Frames.Text, gray, Underline, false, 0, 1);

        Assert.Equal(new Rgb(0), Line(cell));
        Assert.Equal(new Rgb(0x707070), Line(cell with { Background = Frames.Paper }));
        Assert.Equal(Frames.Text, Line(cell with { LineColor = 0 }));

        Rgb Line(TerminalCell shown) =>
            CellColors.OfLine(shown, frame, TerminalFixture.Look, cache);
    }

    /// <summary>A wide character and joined ones have the line once below them, and it moves no text.</summary>
    [AvaloniaFact]
    public void The_line_is_below_wide_text_and_changes_no_glyph()
    {
        var plain = Frames.Of(_fixture.Input.Size, "\u6587|x", "ab");
        var lined = plain;
        foreach (var column in new[] { 0, 1, 2 })
        {
            lined = lined.With(column, 0, cell => cell with { Style = Underline | CurlyUnderline });
        }
        var before = _fixture.Paint(plain);
        var text = Enumerable.Range(0, 3).Select(at => before.Ink(at, 0, Frames.Paper)).ToArray();
        var other = before.Ink(0, 1, Frames.Paper);

        var after = _fixture.Paint(lined);

        Assert.All(Enumerable.Range(0, 3), column =>
        {
            var ink = after.Ink(column, 0, Frames.Paper);
            Assert.Subset(ink.ToHashSet(), text[column].ToHashSet());
            Assert.True(ink.Count > text[column].Count);
        });
        Assert.Equal(other, after.Ink(0, 1, Frames.Paper));
    }
}
