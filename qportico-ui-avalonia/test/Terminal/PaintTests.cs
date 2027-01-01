using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using QPortico.Core.Terminal;
using QPortico.Ui.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>What a frame looks like, pixel by pixel.</summary>
public sealed class PaintTests : IDisposable
{
    private readonly TerminalFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void A_character_looks_the_same_in_every_column(double scaling)
    {
        _fixture.Window.SetRenderScaling(scaling);
        var size = _fixture.Input.Size;

        var pixels = _fixture.Paint(Frames.Of(size, new string('H', size.Columns)));

        var first = pixels.Ink(0, 0, Frames.Paper);
        Assert.NotEmpty(first);
        for (var column = 1; column < size.Columns; column++)
        {
            Assert.Equal(first, pixels.Ink(column, 0, Frames.Paper));
        }
    }

    [AvaloniaFact]
    public void A_wide_character_takes_two_cells_and_the_next_one_keeps_its_place()
    {
        var pixels = _fixture.Paint(Frames.Of(_fixture.Input.Size, "\u6587|H \u6587|H", "  H   H"));

        Assert.Equal(pixels.Ink(2, 1, Frames.Paper), pixels.Ink(2, 0, Frames.Paper));
        Assert.Equal(pixels.Ink(6, 1, Frames.Paper), pixels.Ink(6, 0, Frames.Paper));
        Assert.NotEmpty(pixels.Ink(0, 0, Frames.Paper));
    }

    [AvaloniaTheory]
    [InlineData(6)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(17)]
    [InlineData(31)]
    public void Box_lines_join_across_cells(int points)
    {
        _fixture.Terminal.SetLook(TerminalFixture.Look with { FontPoints = points });
        var pixels = _fixture.Paint(
            Frames.Of(
                _fixture.Input.Size,
                "\u250c\u2500\u252c\u2510",
                "\u2502 \u2502\u2502",
                "\u2514\u2500\u2534\u2518"
            )
        );
        var font = _fixture.Font;
        var y = (font.PixelHeight - font.PixelLine) / 2;
        var x = (font.PixelWidth - font.PixelLine) / 2;

        // The top line from the middle of the first cell to the middle of the last one.
        for (var i = x; i < (3 * font.PixelWidth) + x; i++)
        {
            Assert.Equal(Frames.Text, pixels.At(i / font.PixelWidth, 0, i % font.PixelWidth, y));
        }
        for (var i = y; i < (2 * font.PixelHeight) + y; i++)
        {
            Assert.Equal(Frames.Text, pixels.At(2, i / font.PixelHeight, x, i % font.PixelHeight));
        }
        Assert.Equal(Frames.Paper, pixels.At(0, 0, 0, y));
        Assert.Equal(Frames.Paper, pixels.At(0, 0, x, 0));
    }

    [AvaloniaFact]
    public void Double_lines_leave_their_inside_open()
    {
        var pixels = _fixture.Paint(
            Frames.Of(_fixture.Input.Size, "\u2554\u2566\u2557", "\u2560\u256c\u2563")
        );
        var font = _fixture.Font;
        var (x, y) = (
            (font.PixelWidth - font.PixelLine) / 2,
            (font.PixelHeight - font.PixelLine) / 2
        );

        // The space between the lines runs through the whole cross.
        for (var i = 0; i < font.PixelWidth; i++)
        {
            Assert.Equal(Frames.Paper, pixels.At(1, 1, i, y));
        }
        for (var i = 0; i < font.PixelHeight; i++)
        {
            Assert.Equal(Frames.Paper, pixels.At(1, 1, x, i));
        }
        // The outer line of the corner is closed, and the inner one starts inside it.
        var ink = pixels.Ink(0, 0, Frames.Paper);
        Assert.Equal((ink.Min(p => p.X), ink.Min(p => p.Y)), ink.Order().First());
        Assert.DoesNotContain((x, y), ink);
    }

    [AvaloniaFact]
    public void Every_box_and_block_character_is_drawn_and_all_differ()
    {
        var characters = Enumerable.Range(0x2500, 0xa0).Select(c => ((char)c).ToString()).ToList();
        _fixture.Terminal.SetLook(TerminalFixture.Look with { FontPoints = 24 });
        var size = _fixture.Input.Size;
        var rows = characters.Chunk(size.Columns).Select(row => string.Concat(row)).ToArray();

        var pixels = _fixture.Paint(Frames.Of(size, rows));

        var seen = new Dictionary<string, string>();
        for (var i = 0; i < characters.Count; i++)
        {
            var ink = pixels.Ink(i % size.Columns, i / size.Columns, Frames.Paper);
            Assert.NotEmpty(ink);
            var color = pixels.At(i % size.Columns, i / size.Columns, 1, 1).Value;
            var picture = $"{color:x} {string.Join(' ', ink)}";
            Assert.True(
                seen.TryAdd(picture, characters[i]),
                $"U+{(int)characters[i][0]:X4} looks like U+{(int)seen.GetValueOrDefault(picture, "?")[0]:X4}"
            );
        }
    }

    [AvaloniaFact]
    public void Backgrounds_and_the_selection_fill_whole_cells()
    {
        var frame = Frames
            .Of(_fixture.Input.Size)
            .With(1, 0, cell => cell with { Background = Frames.Red })
            .With(2, 0, cell => cell with { Selected = true });
        var font = _fixture.Font;

        var pixels = _fixture.Paint(frame);

        foreach (var (x, y) in new[] { (0, 0), (font.PixelWidth - 1, font.PixelHeight - 1) })
        {
            Assert.Equal(Frames.Paper, pixels.At(0, 0, x, y));
            Assert.Equal(Frames.Red, pixels.At(1, 0, x, y));
            Assert.Equal(TerminalFixture.Look.Selection, pixels.At(2, 0, x, y));
            Assert.Equal(Frames.Paper, pixels.At(3, 0, x, y));
        }
    }

    [AvaloniaFact]
    public void The_cursor_has_three_shapes_and_an_outline_without_the_focus()
    {
        var frame = Frames.Of(_fixture.Input.Size);
        var font = _fixture.Font;
        var whole = font.PixelWidth * font.PixelHeight;

        Assert.Equal(whole, Ink(CursorShape.Block));
        Assert.Equal(font.PixelWidth * 2 * font.PixelLine, Ink(CursorShape.Underline));
        Assert.Equal(font.PixelHeight * 2 * font.PixelLine, Ink(CursorShape.Bar));
        _fixture.Terminal.Focusable = false;
        _fixture.Window.FocusManager!.Focus(null);
        Assert.InRange(Ink(CursorShape.Block), 1, whole / 2);

        int Ink(CursorShape shape) =>
            _fixture
                .Paint(frame with { Cursor = new TerminalCursor(3, 1, true, shape, Frames.Red) })
                .Ink(3, 1, Frames.Paper)
                .Count;
    }

    [AvaloniaTheory]
    [InlineData(TerminalStyle.Underline)]
    [InlineData(TerminalStyle.Strikethrough)]
    [InlineData(TerminalStyle.Overline)]
    public void A_line_crosses_blank_cells_too(TerminalStyle style)
    {
        var frame = Frames.Of(_fixture.Input.Size).With(0, 0, cell => cell with { Style = style });

        var ink = _fixture.Paint(frame).Ink(0, 0, Frames.Paper);

        Assert.Equal(_fixture.Font.PixelWidth * _fixture.Font.PixelLine, ink.Count);
    }

    [AvaloniaFact]
    public void Marks_and_joined_characters_stay_in_their_row_and_move_nothing()
    {
        var frame = Frames
            .Of(_fixture.Input.Size, "xH", " H")
            .With(0, 0, cell => cell with { Text = "e\u0301" });

        var pixels = _fixture.Paint(frame);

        Assert.NotEmpty(pixels.Ink(0, 0, Frames.Paper));
        Assert.Equal(pixels.Ink(1, 1, Frames.Paper), pixels.Ink(1, 0, Frames.Paper));
    }

    [AvaloniaFact]
    public void Text_on_a_background_of_its_own_stays_readable()
    {
        var frame = Frames.Of(new TerminalSize(1, 1));
        var cache = new Dictionary<CellColors, Rgb>();
        var gray = new Rgb(0x808080);

        Assert.Equal(new Rgb(0), Colors(new Rgb(0x707070), gray).Text);
        Assert.Equal(new Rgb(0xffffff), Colors(new Rgb(0x202020), new Rgb(0x101010)).Text);
        Assert.Equal(gray, Colors(gray, gray).Text);
        Assert.Equal(new Rgb(0xeeeeee), Colors(new Rgb(0xeeeeee), Frames.Paper).Text);

        CellColors Colors(Rgb text, Rgb behind) =>
            CellColors.Of(
                new TerminalCell("x", 1, text, behind, TerminalStyle.None, false),
                frame,
                TerminalFixture.Look,
                cache
            );
    }
}
