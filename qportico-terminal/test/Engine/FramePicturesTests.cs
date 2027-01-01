using System.Text;
using QPortico.Core.Terminal;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The pictures of a frame: their places, limits, and what stays when the terminal goes on.</summary>
public sealed class FramePicturesTests
{
    private static TestTerminal Create(int columns = 20, int rows = 5, int scrollback = 100) =>
        new(columns, rows, scrollback);

    /// <summary>Each place: column, row, columns by rows, the first cell in the picture.</summary>
    private static string Places(TerminalFrame frame)
    {
        PictureCheck.Check(frame);
        return string.Join(
            ' ',
            frame.Pictures.Select(place =>
                $"{(place.Picture == null ? "-" : "")}{place.Column},{place.Row}:"
                + $"{place.Columns}x{place.Rows}[{place.FromColumn},{place.FromRow}]"
            )
        );
    }

    [Theory]
    [InlineData("", "2,1:4x2[0,0]")]
    // Text in the middle cuts the first row, and the second one stays whole.
    [InlineData("\e[2;4HX", "2,1:1x1[0,0] 4,1:2x1[2,0] 2,2:4x1[0,1]")]
    [InlineData("\e[2;3HX\e[3;3HX", "3,1:3x2[1,0]")]
    // Both rows move, or only one.
    [InlineData("\e[H\e[1L", "2,2:4x2[0,0]")]
    [InlineData("\e[2;1H\e[1@", "3,1:4x1[0,0] 2,2:4x1[0,1]")]
    // The rows are swapped, so they do not go on.
    [InlineData("\e[3;4r\e[3;1H\e[L\e[r", "2,1:4x1[0,0] 2,3:4x1[0,1]")]
    [InlineData("\e[2J", "")]
    [InlineData("\e[?1049h", "")]
    public void Cells_that_go_on_are_one_place(string change, string places)
    {
        using var terminal = Create();

        terminal.Write($"\e[2;3H{PictureCheck.Filled(4, 2)}{change}");

        Assert.Equal(places, Places(terminal.Frame));
    }

    /// <summary>The first row shows cells 0 to 2 of row 4 of picture 1; the second one goes on or not.</summary>
    [Theory]
    [InlineData(1, 0, 5, 1)]
    // Another picture whose part would fit.
    [InlineData(2, 0, 5, 2)]
    // A row that is missing, repeated, or the one before.
    [InlineData(1, 0, 6, 2)]
    [InlineData(1, 0, 4, 2)]
    [InlineData(1, 0, 3, 2)]
    // The same picture, shifted.
    [InlineData(1, 1, 5, 2)]
    public void Only_the_next_part_of_the_same_picture_continues_a_place(
        uint picture,
        ushort column,
        ushort row,
        int places
    )
    {
        var pictures = new FramePictures(null);
        var cells = new TerminalCell[5];

        pictures.Add(0, Parts(5, 1, 3, new(1, 0, 4)), cells);
        pictures.Add(1, Parts(5, 1, 3, new(picture, column, row)), cells);

        PicturePlace[] expected =
            places == 1
                ? [new(null, 1, 0, 3, 2, 0, 4)]
                : [new(null, 1, 0, 3, 1, 0, 4), new(null, 1, 1, 3, 1, column, row)];
        Assert.Equal(expected, pictures.Take());
    }

    /// <summary>The first row has a picture over the edge, the second one a picture past it.</summary>
    [Fact]
    public void Parts_past_the_last_cell_of_the_frame_are_cut()
    {
        var pictures = new FramePictures(null);
        var cells = new TerminalCell[4];

        pictures.Add(0, Parts(9, 2, 5, new(1, 0, 0)), cells);
        pictures.Add(1, Parts(9, 4, 3, new(2, 0, 0)), cells);

        Assert.Equal([new PicturePlace(null, 2, 0, 2, 1, 0, 0)], pictures.Take());
        Assert.Equal(
            [false, false, true, true],
            cells.Select(cell => cell.Style.HasFlag(TerminalStyle.Picture))
        );
    }

    /// <summary>A row with consecutive parts of one picture.</summary>
    private static RowPictures Parts(int columns, int at, int length, PicturePart first)
    {
        var row = new RowPictures(columns, null);
        row.Put(
            at,
            [
                .. Enumerable
                    .Range(0, length)
                    .Select(i => first with { Column = (ushort)(first.Column + i) }),
            ]
        );
        return row;
    }

    /// <summary>Two pictures side by side and one over the other, with cells that would fit.</summary>
    [Fact]
    public void Two_pictures_are_two_places()
    {
        using var terminal = Create();
        var one = PictureCheck.Filled(2, 1);

        var frame = terminal.Write($"{one}\e[1;3H{one}\e[2;1H{one}").Frame;

        Assert.Equal("0,0:2x1[0,0] 2,0:2x1[0,0] 0,1:2x1[0,0]", Places(frame));
        Assert.Equal(3, frame.Pictures.Select(place => place.Picture).Distinct().Count());
        // The next frame has the same objects, by which a view finds what it made of them.
        Assert.Equal(frame.Pictures, terminal.Write("\e[5;5Hx").Frame.Pictures);
    }

    [Fact]
    public void A_place_has_the_picture_with_its_pixels_and_cell()
    {
        using var terminal = Create();
        terminal.Emulator.SetCellPixels(new CellPixels(4, 6));
        terminal.Write("\eP;1q#1;2;100;0;0#1~~~~~\e\\");
        terminal.Emulator.SetCellPixels(new CellPixels(9, 9));

        var place = Assert.Single(terminal.Frame.Pictures);

        Assert.Equal((2, 1), (place.Columns, place.Rows));
        var picture = place.Picture!;
        Assert.Equal((5, 6, new CellPixels(4, 6)), (picture.Width, picture.Height, picture.Cell));
        Assert.All(PictureCheck.Pixels(picture), pixel => Assert.Equal(0xFFFF_0000, pixel));
        Assert.Throws<ArgumentOutOfRangeException>(() => picture.CopyTo(new uint[29]));
    }

    [Fact]
    public void A_view_of_the_scrollback_shows_the_rows_there()
    {
        using var terminal = Create(rows: 3);
        terminal.Write($"\r\n{PictureCheck.Filled(3, 4)}");
        Assert.Equal("0,0:3x3[0,1]", Places(terminal.Frame));

        terminal.Emulator.ScrollTo(2);
        Assert.Equal("0,1:3x2[0,0]", Places(terminal.Frame));
        terminal.Emulator.ScrollTo(1);
        Assert.Equal("0,0:3x3[0,0]", Places(terminal.Frame));

        // One place over the stored rows and the live ones, cut at the new edge.
        terminal.Emulator.Resize(new TerminalSize(2, 5));
        Assert.Equal("0,1:2x4[0,0]", Places(terminal.Frame));
    }

    /// <summary>
    /// The frame that is painted keeps its pictures, whatever the terminal does with them and with their
    /// numbers.
    /// </summary>
    [Theory]
    [InlineData("\e[2J")]
    [InlineData("\ec")]
    [InlineData("\e[2J\e[3J\e[H")]
    public void An_old_frame_keeps_what_it_shows(string change)
    {
        using var terminal = Create();
        var before = terminal.Write(PictureCheck.Filled(4, 2, red: 100)).Frame;
        var (places, cells) = (before.Pictures, before.Cells.ToArray());

        terminal.Write(change + PictureCheck.Filled(4, 2, red: 0));
        var after = terminal.Frame;
        terminal.Dispose();

        Assert.Equal(places, before.Pictures);
        Assert.Equal(cells, before.Cells.ToArray());
        Assert.Equal(0xFFFF_0000, PictureCheck.Pixels(before.Pictures[0].Picture!)[0]);
        Assert.Equal(0xFF00_0000, PictureCheck.Pixels(after.Pictures[0].Picture!)[0]);
    }

    /// <summary>One worker writes while another thread reads the pixels of older frames.</summary>
    [Fact]
    public async Task A_frame_is_read_while_the_terminal_writes()
    {
        using var terminal = Create();
        var red = 0;
        var stop = TestContext.Current.CancellationToken;
        for (var round = 0; round < 50; round++)
        {
            var frame = terminal
                .Write($"\e[H\e[2J{PictureCheck.Filled(10, 5, red)}\e[H\eP;1q#3!50~\e\\")
                .Frame;
            var pictures = frame.Pictures.Select(place => place.Picture!).Distinct().ToArray();
            var first = pictures.Select(PictureCheck.Pixels).ToArray();
            var reads = Task.Run(() => pictures.Select(PictureCheck.Pixels).ToArray(), stop);
            red = (red + 20) % 101;
            // Older pixels under the new picture are read now.
            terminal.Write($"\e[H{PictureCheck.Dots(10, 5)}\e[2J");
            Assert.Equal(first, await reads.WaitAsync(TestSettings.Bound, stop));
        }
    }

    /// <summary>The largest picture has as many pixels as a frame may keep.</summary>
    [Fact]
    public void The_pixels_of_a_frame_are_bounded()
    {
        Assert.Equal(16_777_216, FramePictures.MostPixels);
        using var terminal = Create(100, 40);
        // Each has 10 by 10 cells and 3,200,000 pixels, so five have 16,000,000.
        terminal.Emulator.SetCellPixels(new CellPixels(160, 200));
        const string Large = "\ePq\"1;1;1600;2000?\e\\";
        for (var i = 0; i < 6; i++)
        {
            terminal.Write($"\e[1;{i * 10 + 1}H{Large}");
        }
        terminal.Write($"\e[31;1H{PictureCheck.Filled(1, 1)}");

        var frame = terminal.Frame;

        Assert.Equal(6, frame.Pictures.Count(place => place.Picture != null));
        Assert.Equal(
            [true, true, true, true, true, false, true],
            frame.Pictures.Select(place => place.Picture != null)
        );
        Assert.InRange(
            frame.Pictures.Sum(place => (long)(place.Picture?.Width * place.Picture?.Height ?? 0)),
            1,
            FramePictures.MostPixels
        );
        // The picture is there; only the frame had too many.
        for (var row = 1; row <= 10; row++)
        {
            terminal.Write($"\e[{row};1H\e[10X");
        }
        Assert.Equal(6, terminal.Frame.Pictures.Count(place => place.Picture != null));

        terminal.Write("\e[2J\e[H\ePq\"1;1;4096;4096?\e\\");
        Assert.NotNull(Assert.Single(terminal.Frame.Pictures).Picture);
    }

    /// <summary>Further cells have their mark, so a view knows that they are no blanks.</summary>
    [Fact]
    public void The_places_of_a_frame_are_bounded()
    {
        using var terminal = Create(100, 50);
        terminal.Write(PictureCheck.Filled(100, 50));
        for (var row = 1; row <= 50; row++)
        {
            // Cuts each row in another way: 50 places in each.
            for (var column = row % 2 + 1; column <= 100; column += 2)
            {
                terminal.Write($"\e[{row};{column}Hx");
            }
        }

        var frame = terminal.Frame;

        Assert.Equal(1024, frame.Pictures.Length);
        Assert.Equal(20, frame.Pictures[^1].Row);
        Assert.Equal(
            2500,
            frame.Cells.ToArray().Count(cell => cell.Style.HasFlag(TerminalStyle.Picture))
        );
        Assert.Single(terminal.Write($"\e[H{PictureCheck.Filled(100, 50)}").Frame.Pictures);
    }

    [Fact]
    public void A_picture_that_went_leaves_its_place()
    {
        var events = new TestScreen();
        using var small = new EngineEmulatorFactory(new PictureBudget(100)).Create(
            new TerminalSize(20, 5),
            9,
            TestTerminal.Colors,
            events
        );

        small.Write(Encoding.ASCII.GetBytes($"\e[2;2H{PictureCheck.Dots(3, 2)}"));

        Assert.Equal("-1,1:3x2[0,0]", Places(small.Capture()));
    }

    /// <summary>All terminals of a factory share the limit, also when one failed.</summary>
    [Fact]
    public void A_terminal_that_failed_gives_its_memory_back()
    {
        var all = new PictureBudget(25_000);
        var factory = new EngineEmulatorFactory(all);
        var (first, second) = (new TestScreen(), new TestScreen());
        var size = new TerminalSize(20, 5);
        using var other = factory.Create(size, 9, TestTerminal.Colors, second);
        using (var emulator = factory.Create(size, 9, TestTerminal.Colors, first))
        {
            first.Reported = () => throw new InvalidOperationException("broken");
            emulator.Write("\eP;1q!65~\e\\"u8);
            Assert.Throws<InvalidOperationException>(() => emulator.Write("\eP;1q~\e\\\e[c"u8));
            Assert.InRange(all.Used, 23_000, 25_000);
            other.Write("\eP;1q!65~\e\\"u8);
            Assert.Null(Assert.Single(other.Capture().Pictures).Picture);
        }

        Assert.Equal(0, all.Used);
        other.Write("\e[2J\e[H\eP;1q!65~\e\\"u8);
        Assert.NotNull(Assert.Single(other.Capture().Pictures).Picture);
    }

    [Fact]
    public void A_picture_that_arrives_can_be_dropped()
    {
        using var terminal = Create();
        terminal.Write("a\eP;1q~~");
        Assert.Equal(
            (true, 5L),
            (terminal.Emulator.ReceivingPicture, terminal.Emulator.HiddenBytes)
        );

        terminal.Emulator.ShowOutput();
        Assert.False(terminal.Emulator.ReceivingPicture);
        Assert.Equal("ab||||", terminal.Write("b").Screen());
        Assert.Empty(terminal.Frame.Pictures);

        Assert.False(terminal.Write("\e]2;x").Emulator.ReceivingPicture);
        Assert.False(terminal.Write("\a\eP$q").Emulator.ReceivingPicture);
        Assert.False(terminal.Write("\e\\\ePq~\e\\").Emulator.ReceivingPicture);
    }

    /// <summary>Off drops the picture that arrives, and on again does not start in its middle.</summary>
    [Theory]
    [InlineData("\e\\")]
    [InlineData("\a")]
    public void The_setting_changes_inside_a_picture(string end)
    {
        using var terminal = Create();
        terminal.Write(PictureCheck.Filled(2, 1) + "\e[3;1H\eP;1q!65~");

        terminal.Emulator.SetPictures(false);
        Assert.False(terminal.Emulator.ReceivingPicture);
        Assert.True(terminal.Emulator.HiddenBytes > 0);
        terminal.Emulator.SetPictures(true);
        terminal.Write($"!65~{end}x");

        Assert.Equal("||x||", terminal.Screen());
        // The picture before stays.
        Assert.Equal("0,0:2x1[0,0]", Places(terminal.Frame));
        terminal.Emulator.SetPictures(false);
        Assert.Equal("0,0:2x1[0,0]", Places(terminal.Frame));
        // Both ends count for a picture that is ignored, or later output would stay hidden.
        Assert.Equal("||xy||", terminal.Write($"\ePq~{end}y").Screen());
        terminal.Emulator.SetPictures(true);
        Assert.Equal(2, terminal.Write(PictureCheck.Filled(1, 1)).Frame.Pictures.Length);
    }

    /// <summary>The pixels were cut for the first size and are placed with the second.</summary>
    [Theory]
    [InlineData(256, 256, 4, 4, "2,0:18x5[0,0]")]
    [InlineData(4, 4, 256, 256, "2,1:1x1[0,0]")]
    [InlineData(10, 20, 0, int.MaxValue, "2,1:18x1[0,0]")]
    public void The_size_of_a_cell_changes_inside_a_picture(
        int width,
        int height,
        int nextWidth,
        int nextHeight,
        string places
    )
    {
        using var terminal = Create();
        terminal.Emulator.SetCellPixels(new CellPixels(width, height));
        terminal.Write("\e[2;3H\eP;1q!9999~-!9999~-!9999~");

        terminal.Emulator.SetCellPixels(new CellPixels(nextWidth, nextHeight));
        terminal.Write("\e\\");

        Assert.Equal(places, Places(terminal.Frame));
    }
}
