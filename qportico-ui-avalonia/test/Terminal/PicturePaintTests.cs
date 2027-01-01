using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using QPortico.App.Tests.Session;
using QPortico.Core.Terminal;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>What pictures in a frame look like, pixel by pixel.</summary>
public sealed class PicturePaintTests : IDisposable
{
    private static readonly Rgb _blue = new(0x0000c0);

    private readonly TerminalFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    /// <summary>Each pixel has a color of its own, so a shift or a blur by one is seen.</summary>
    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public async Task A_picture_of_this_cell_size_shows_pixel_by_pixel_in_its_cells(double scaling)
    {
        _fixture.Window.SetRenderScaling(scaling);
        var cell = _fixture.Font.Pixels;
        // It ends inside its last column and row; the rest of those is transparent.
        var picture = Coded((3 * cell.Width) - 2, (2 * cell.Height) - 3, cell);

        var pixels = await Paint(Empty.At(picture, 2, 1, 3, 2));

        Check(pixels, 2, 1, 3, 2, (x, y) =>
            x < picture.Width && y < picture.Height ? Code(x, y) : Frames.Paper
        );
        AssertOnlyIn(pixels, 2, 1, 3, 2);
    }

    /// <summary>Scrolled halfway off, or cut by text on its left.</summary>
    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    public async Task A_part_of_a_picture_shows_the_pixels_of_that_part(double scaling)
    {
        _fixture.Window.SetRenderScaling(scaling);
        var cell = _fixture.Font.Pixels;
        var picture = Coded(6 * cell.Width, 6 * cell.Height, cell);

        var pixels = await Paint(Empty.At(picture, 1, 0, 3, 2, fromColumn: 2, fromRow: 3));

        Check(pixels, 1, 0, 3, 2, (x, y) => Code(x + (2 * cell.Width), y + (3 * cell.Height)));
        AssertOnlyIn(pixels, 1, 0, 3, 2);
    }

    /// <summary>After a zoom the picture still covers its cells, whatever their size.</summary>
    [AvaloniaTheory]
    [InlineData(1, 4)]
    [InlineData(1, 7)]
    [InlineData(1, 31)]
    [InlineData(1.25, 7)]
    [InlineData(1.25, 13)]
    [InlineData(1.5, 31)]
    public async Task A_picture_of_another_cell_size_is_scaled_to_the_same_cells(
        double scaling,
        int points
    )
    {
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(4 * cell.Width, 3 * cell.Height, cell);
        _fixture.Window.SetRenderScaling(scaling);
        _fixture.Terminal.SetLook(TerminalFixture.Look with { FontPoints = points });
        Assert.NotEqual(cell, _fixture.Font.Pixels);

        var pixels = await Paint(Empty.At(picture, 1, 1, 3, 2, fromColumn: 1, fromRow: 1));

        Check(pixels, 1, 1, 3, 2, (_, _) => Frames.Red);
        AssertOnlyIn(pixels, 1, 1, 3, 2);
    }

    [AvaloniaFact]
    public async Task A_wide_character_beside_a_picture_keeps_its_cells()
    {
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(cell.Width, cell.Height, cell);
        var text = Frames.Of(_fixture.Input.Size, "\u6587| \u6587|");
        var plain = await Paint(text);

        var pixels = await Paint(text.At(picture, 2, 0, 1, 1));

        Check(pixels, 2, 0, 1, 1, (_, _) => Frames.Red);
        foreach (var column in new[] { 0, 1, 3, 4 })
        {
            Assert.Equal(plain.Ink(column, 0, Frames.Paper), pixels.Ink(column, 0, Frames.Paper));
        }
        Assert.NotEmpty(pixels.Ink(0, 0, Frames.Paper));
    }

    /// <summary>
    /// Backgrounds, pictures, text, cursor. No cell has both text and a picture, but marks of a row reach into
    /// the next one; the text here stands for them.
    /// </summary>
    [AvaloniaFact]
    public async Task Pictures_are_over_backgrounds_and_under_text_and_the_cursor()
    {
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(3 * cell.Width, cell.Height, cell, (x, _) =>
            x < cell.Width ? 0 : 0xffff0000
        );
        var frame = Empty
            .At(picture, 0, 0, 3, 1)
            .With(0, 0, c => c with { Background = _blue })
            .With(1, 0, c => c with { Text = "\u2584" });

        var pixels = await Paint(
            frame with
            {
                Cursor = new TerminalCursor(2, 0, true, CursorShape.Bar, _blue),
            }
        );

        Assert.Equal(_blue, pixels.At(0, 0, 1, 1));
        Assert.Equal(Frames.Red, pixels.At(1, 0, 0, 0));
        Assert.Equal(Frames.Text, pixels.At(1, 0, 0, cell.Height - 1));
        Assert.Equal(_blue, pixels.At(2, 0, 0, 0));
        Assert.Equal(Frames.Red, pixels.At(2, 0, cell.Width - 1, 0));
    }

    [AvaloniaFact]
    public async Task The_selection_covers_a_picture_by_half()
    {
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(2 * cell.Width, cell.Height, cell, (x, _) =>
            x % 2 == 0 ? 0 : 0xffff0000
        );
        var frame = Empty.At(picture, 0, 0, 2, 1).With(1, 0, c => c with { Selected = true });

        var pixels = await Paint(frame);

        var odd = cell.Width % 2;
        Assert.Equal(Frames.Red, pixels.At(0, 0, 1, 0));
        // Red and the blue of the selection; where nothing is painted the selection shows as on a blank.
        var mixed = pixels.At(1, 0, 1 - odd, 0);
        Assert.InRange(mixed.R, 126, 129);
        Assert.InRange(mixed.B, 126, 129);
        Assert.Equal(0, mixed.G);
        Assert.Equal(TerminalFixture.Look.Selection, pixels.At(1, 0, odd, 0));
        Assert.Equal(Frames.Paper, pixels.At(2, 0, 0, 0));
    }

    /// <summary>One that was dropped, and one whose bitmap is not ready: painting does not wait.</summary>
    [AvaloniaTheory]
    [InlineData(1, false)]
    [InlineData(1.25, true)]
    public void Without_a_bitmap_an_empty_frame_shows(double scaling, bool hasPicture)
    {
        _fixture.Window.SetRenderScaling(scaling);
        var picture = new FakePicture(1, 1, CellPixels.Standard)
        {
            Copying = () => Assert.Fail("Painting made a bitmap"),
        };

        var pixels = _fixture.Paint(Empty.At(hasPicture ? picture : null, 1, 1, 3, 2));

        var (font, line) = (_fixture.Font, _fixture.Font.PixelLine);
        var (width, height) = (3 * font.PixelWidth, 2 * font.PixelHeight);
        Check(pixels, 1, 1, 3, 2, (x, y) =>
            x < line || y < line || x >= width - line || y >= height - line
                ? PicturePainter.Neutral
                : Frames.Paper
        );
        AssertOnlyIn(pixels, 1, 1, 3, 2);
    }

    [AvaloniaFact]
    public async Task Cells_of_a_picture_without_a_place_show_an_empty_frame()
    {
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(cell.Width, cell.Height, cell);
        var frame = Empty.At(picture, 0, 0, 1, 1);
        for (var column = 3; column < 6; column++)
        {
            frame = frame.With(column, 0, c => c with { Style = TerminalStyle.Picture });
        }

        var pixels = await Paint(frame);

        Check(pixels, 0, 0, 1, 1, (_, _) => Frames.Red);
        Assert.Equal(PicturePainter.Neutral, pixels.At(3, 0, 0, cell.Height / 2));
        Assert.Equal(PicturePainter.Neutral, pixels.At(4, 0, 0, 0));
        Assert.Equal(Frames.Paper, pixels.At(4, 0, 0, cell.Height / 2));
        Assert.Empty(pixels.Ink(2, 0, Frames.Paper));
        Assert.Empty(pixels.Ink(6, 0, Frames.Paper));
    }

    [AvaloniaFact]
    public async Task All_1024_places_of_a_frame_are_painted()
    {
        _fixture.Terminal.SetLook(TerminalFixture.Look with { FontPoints = 6 });
        var size = _fixture.Input.Size;
        Assert.True(size.Columns * size.Rows / 2 >= 1024);
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(cell.Width, cell.Height, cell);
        var places = Enumerable
            .Range(0, 1024)
            .Select(i => (Column: i * 2 % (size.Columns / 2 * 2), Row: i / (size.Columns / 2)))
            .ToList();
        var frame = Empty with
        {
            Pictures =
            [
                .. places.Select(at => new PicturePlace(picture, at.Column, at.Row, 1, 1, 0, 0)),
            ],
        };

        var pixels = await Paint(frame);

        Assert.All(places, at => Assert.Equal(Frames.Red, pixels.At(at.Column, at.Row, 1, 1)));
    }

    /// <summary>The zoom is not part of what the cache keeps, so no step of it makes a bitmap.</summary>
    [AvaloniaFact]
    public async Task A_new_zoom_for_each_frame_makes_no_further_bitmap()
    {
        var copies = 0;
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(2 * cell.Width, cell.Height, cell)
        {
            Copying = () => Interlocked.Increment(ref copies),
        };
        for (var points = 4; points <= 40; points += 4)
        {
            _fixture.Terminal.SetLook(TerminalFixture.Look with { FontPoints = points });

            var pixels = await Paint(Empty.At(picture, 0, 0, 2, 1));

            Assert.Equal(Frames.Red, pixels.At(1, 0, 0, 0));
        }

        Assert.Equal((1, 1), (copies, _fixture.Pictures.Count));
    }

    /// <summary>
    /// The toolkit paints what was recorded later, on a thread of its own in the program, so a bitmap can go
    /// between the two.
    /// </summary>
    [AvaloniaFact]
    public async Task A_bitmap_freed_after_the_paint_was_recorded_still_shows()
    {
        var cell = _fixture.Font.Pixels;
        var picture = new FakePicture(cell.Width, cell.Height, cell);
        var frame = Empty.At(picture, 0, 0, 1, 1);
        await Task.Run(
            () => _fixture.Pictures.Prepare(frame),
            TestContext.Current.CancellationToken
        );
        // It is over the terminal, so its paint is recorded next.
        var after = new RenderProbe(() => _fixture.Pictures.SetOpen(false));
        _fixture.Window.Content = null;
        _fixture.Window.Content = new Panel { Children = { _fixture.Terminal, after } };

        var pixels = _fixture.Paint(frame);

        Assert.Equal(0, _fixture.Pictures.Count);
        Assert.Equal(Frames.Red, pixels.At(0, 0, 1, 1));
    }

    [AvaloniaFact]
    public void Leaving_the_window_leaves_the_place_and_not_the_picture()
    {
        var picture = new FakePicture(1, 1, CellPixels.Standard);
        _fixture.Terminal.Show(Empty.At(picture, 1, 1, 3, 2));

        _fixture.Window.Content = null;

        Assert.Equal(
            new PicturePlace(null, 1, 1, 3, 2, 0, 0),
            Assert.Single(_fixture.Terminal.Frame!.Pictures)
        );
    }

    [AvaloniaFact]
    public void A_screen_reader_gets_one_word_for_each_picture_and_none_for_a_new_step_of_an_animation()
    {
        var cell = new CellPixels(8, 16);
        var (first, second) = (new FakePicture(16, 32, cell), new FakePicture(8, 16, cell));
        var frame = Frames
            .Of(_fixture.Input.Size, "a  b", "c")
            .At(first, 1, 0, 2, 1)
            // The same picture, cut by a scroll inside a region.
            .At(first, 1, 2, 2, 1, fromRow: 1)
            .At(second, 0, 3, 1, 1);
        var peer = ControlAutomationPeer.CreatePeerForElement(_fixture.Terminal);
        var changes = new List<object?>();
        peer.PropertyChanged += (_, change) => changes.Add(change.NewValue);

        _fixture.Terminal.Show(frame);
        _fixture.Terminal.Show(
            frame with
            {
                Pictures = [.. frame.Pictures[..2], frame.Pictures[2] with { Picture = first }],
            }
        );
        _fixture.Terminal.Show(
            frame with
            {
                Pictures =
                [
                    .. frame.Pictures[..2],
                    frame.Pictures[2] with
                    {
                        Picture = new FakePicture(8, 16, cell),
                    },
                ],
            }
        );

        Assert.Equal("a Picture  b\nc\n\n Picture", changes[0]);
        Assert.Equal("a Picture  b\nc", changes[1]);
        Assert.Equal("a Picture  b\nc\n\n Picture", changes[2]);
        Assert.Equal(changes[2], Assert.IsAssignableFrom<IValueProvider>(peer).Value);
    }

    private sealed class RenderProbe(Action rendered) : Control
    {
        public override void Render(DrawingContext context) => rendered();
    }

    private TerminalFrame Empty => Frames.Of(_fixture.Input.Size);

    private static FakePicture Coded(int width, int height, CellPixels cell) =>
        new(width, height, cell, (x, y) => 0xff000000 | (uint)Code(x, y).Value);

    private static Rgb Code(int x, int y) => new(((x + 1) << 16) | ((y + 1) << 8) | 0x40);

    private async Task<Pixels> Paint(TerminalFrame frame)
    {
        await Task.Run(() => _fixture.Pictures.Prepare(frame));
        return _fixture.Paint(frame);
    }

    /// <summary>Compares all pixels of a rectangle of cells.</summary>
    private void Check(
        Pixels pixels,
        int column,
        int row,
        int columns,
        int rows,
        Func<int, int, Rgb> expected
    )
    {
        var cell = _fixture.Font.Pixels;
        for (var y = 0; y < rows * cell.Height; y++)
        {
            for (var x = 0; x < columns * cell.Width; x++)
            {
                var found = pixels.At(column, row, x, y);
                Assert.True(expected(x, y) == found, $"{found} at {x},{y}");
            }
        }
    }

    /// <summary>Everything else in the window has the color of the background.</summary>
    private void AssertOnlyIn(Pixels pixels, int column, int row, int columns, int rows)
    {
        var cell = _fixture.Font.Pixels;
        var origin = _fixture.Terminal.Origin * _fixture.Font.Scaling;
        var cells = new Rect(
            Math.Round(origin.X) + (column * cell.Width),
            Math.Round(origin.Y) + (row * cell.Height),
            columns * cell.Width,
            rows * cell.Height
        );
        Assert.Equal([], pixels.Outside(cells, Frames.Paper).Take(3));
    }
}
