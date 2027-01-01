using System.Text;
using QPortico.Terminal.Engine;
using static System.FormattableString;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>Each limit of a picture one below, at and above. The numbers are the documented ones.</summary>
public sealed class SixelBoundsTests
{
    /// <summary>The bytes of a tile of 64 by 60 pixels.</summary>
    private const int Tile = 7680;

    [Theory]
    [InlineData(4095, 4095)]
    [InlineData(4096, 4096)]
    [InlineData(4097, 4096)]
    [InlineData(65_535, 4096)]
    [InlineData(65_536, 4096)]
    [InlineData(int.MaxValue, 4096)]
    public void A_picture_is_at_most_4096_wide(int count, int width)
    {
        Assert.Equal((width, 1), Size($"!{count}@"));
        Assert.Equal((width, 1), Size($"!{count}?$!{count}@"));
        Assert.Equal((4096, 1), Size($"!{count}0000000000000000000@"));
    }

    [Theory]
    [InlineData(681, 4092)]
    [InlineData(682, 4096)]
    [InlineData(683, 4096)]
    [InlineData(5000, 4096)]
    public void A_picture_is_at_most_4096_high(int bands, int height) =>
        Assert.Equal((1, height), Size(string.Concat(Enumerable.Repeat("~-", bands)) + "~$~"));

    [Theory]
    [InlineData(4096, 4096, 4096, 4096)]
    [InlineData(4097, 2, 1, 1)]
    [InlineData(2, 4097, 1, 1)]
    [InlineData(65_536, 65_536, 1, 1)]
    public void A_size_over_4096_does_not_count(int width, int height, int columns, int rows)
    {
        Assert.Equal((columns, rows), Size($"\"1;1;{width};{height}@"));
        Assert.Equal((3, 2), Size($"\"1;1;3;2\"1;1;{Math.Max(width, 4097)};{height}@"));
    }

    [Theory]
    [InlineData("!9@", "333")]
    [InlineData("!2@@@@", "333")]
    [InlineData("\"1;1;9;1@", "3kk")]
    [InlineData("!4?@$@", "3")]
    public void What_goes_past_the_right_edge_is_cut(string data, string pixels)
    {
        var probe = new PictureProbe { MostWidth = 3 }.Send(data, "");

        Assert.Equal(pixels, PictureProbe.Show(probe.Picture));
    }

    [Theory]
    [InlineData(65_534)]
    [InlineData(65_535)]
    [InlineData(65_536)]
    [InlineData(70_000)]
    public void A_picture_has_at_most_65535_colors(int count)
    {
        var data = new StringBuilder();
        for (var i = 0; i < count; i++)
        {
            data.Append(i % 4096 == 0 && i > 0 ? "-" : "");
            data.Append(Invariant($"#{i % 3};2;{i % 101};{i / 101 % 101};{i / 10_201}@"));
        }

        var picture = new PictureProbe().Send(data.ToString()).Picture;

        var pixels = PictureProbe.Pixels(picture);
        var colors = Enumerable.Range(0, count).Select(i => pixels[i / 4096 * 6 * 4096 + i % 4096]);
        Assert.Equal(Math.Min(count, 65_535), colors.Distinct().Count());
        // Further colors paint with the last one that was new.
        var last = pixels[65_534 / 4096 * 6 * 4096 + 65_534 % 4096];
        Assert.All(colors.Skip(65_535), color => Assert.Equal(last, color));
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(100, false)]
    [InlineData(101, true)]
    [InlineData(5000, true)]
    public void Too_much_data_drops_the_picture(int length, bool drops)
    {
        foreach (var size in new[] { 1, 7, 5000 })
        {
            var probe = new PictureProbe();
            var budget = new WorkBudget();
            var command = new PictureCommand(budget, probe.Screen.Modes, probe, 100);
            command.Begin(default);
            foreach (var piece in Encoding.ASCII.GetBytes(new string('@', length)).Chunk(size))
            {
                command.Read(piece);
            }
            // The rest is not decoded.
            var work = budget.Done;
            command.Read("@"u8);
            Assert.Equal(length < 100, budget.Done > work);

            command.End(true);
            Assert.Equal(drops || length == 100 ? 0 : 1, probe.Pictures.Count);

            // The next picture has the whole limit.
            command.Begin(default);
            command.Read("@"u8);
            command.End(true);
            Assert.Equal(1, probe.Pictures[^1].Width);
            // Nothing of the picture stays in the decoder.
            work = budget.Done;
            command.Read("@"u8);
            Assert.Equal(work, budget.Done);
        }
        Assert.Equal(67_108_864, PictureCommand.MostData);
    }

    /// <summary>What a program announces or skips takes no memory; only painted tiles do.</summary>
    [Theory]
    [InlineData("\"1;1;4096;4096?", 0)]
    [InlineData("\"1;1;4096;4096!4096?-!4096?", 0)]
    [InlineData("\"1;1;4096;4096@", 1)]
    [InlineData("!4095?~", 1)]
    [InlineData("!63?~~", 2)]
    [InlineData("~---------~", 1)]
    [InlineData("~----------~", 2)]
    [InlineData("!4096~", 64)]
    [InlineData("!4096~$!4096~$!4096~-!4096~", 64)]
    public void Memory_is_taken_for_painted_tiles_only(string data, int tiles)
    {
        var output = Encoding.ASCII.GetBytes($"\ePq{data}\e\\");
        var probe = new PictureProbe();
        var allocated = Allocated(probe, output);

        Assert.InRange(allocated, tiles * Tile, tiles * (Tile + 32) + 12_000);
        // The transparent color, the fill, and one that paints.
        var colors = tiles == 0 ? 2 : 3;
        Assert.Equal(tiles * Tile + colors * sizeof(uint), probe.Pictures[1].Bytes);
    }

    /// <summary>The largest picture, painted several times over, takes 69 rows of 64 tiles.</summary>
    [Fact]
    public void A_picture_takes_at_most_34_million_bytes()
    {
        var band = string.Concat(Enumerable.Repeat("!9999~$!4096N$!65535o-", 800));
        var output = Encoding.ASCII.GetBytes($"\ePq\"1;1;4096;4096{band}\e\\");
        var probe = new PictureProbe();

        var allocated = Allocated(probe, output);

        var picture = probe.Pictures[1];
        Assert.Equal((4096, 4096), (picture.Width, picture.Height));
        Assert.InRange(picture.Bytes, 69 * 64 * Tile, 69 * 64 * Tile + 100);
        Assert.InRange(allocated, picture.Bytes, picture.Bytes + 300_000);
    }

    [Fact]
    public void Colors_that_are_not_painted_take_no_memory()
    {
        var colors = Enumerable
            .Range(0, 20_000)
            .Select(i => $"#{i % 2000};2;{i % 101};{i / 200};7?");
        var output = Encoding.ASCII.GetBytes($"\ePq{string.Concat(colors)}$@\e\\");
        var probe = new PictureProbe();

        Assert.InRange(Allocated(probe, output), Tile, Tile + 12_000);
    }

    [Theory]
    [InlineData("!4096~$")]
    [InlineData("!4096@$")]
    public void Work_ends_a_write_inside_a_picture(string repeated)
    {
        var screen = new PictureProbe().Screen;
        var output = Encoding.ASCII.GetBytes(
            "\ePq" + string.Concat(Enumerable.Repeat(repeated, 4_000_000 / repeated.Length))
        );

        var read = screen.WriteOnce(output);

        // One call of the parser has 128 bytes.
        Assert.InRange(read, 1, output.Length - 1);
        Assert.InRange(screen.Budget.Done, WorkBudget.Limit, WorkBudget.Limit + 128 * 1000);
        Assert.InRange(screen.WriteOnce(output.AsSpan(read)), 1, output.Length - read - 1);
        Assert.True(screen.Interpreter.HiddenBytes > read);
    }

    /// <summary>These 1,100 bytes take all the memory a picture can have.</summary>
    [Fact]
    public void Memory_ends_a_write_inside_a_picture()
    {
        var screen = new PictureProbe().Screen;
        var output = Encoding.ASCII.GetBytes(
            "\ePq" + string.Concat(Enumerable.Repeat("!4096~----------", 69))
        );

        var before = GC.GetAllocatedBytesForCurrentThread();
        var read = screen.WriteOnce(output);

        Assert.InRange(read, 1, output.Length / 2);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 1, 2600 * Tile);
    }

    /// <summary>At least one unit for each sixel or repeat and for each 8 pixels.</summary>
    [Theory]
    [InlineData("~", 1)]
    [InlineData("?", 1)]
    [InlineData("!4096?", 1)]
    [InlineData("!4096~", 3072)]
    [InlineData("!9999~!9999~", 3073)]
    [InlineData("~~~~~~~~~~~~", 12)]
    public void Work_is_counted(string data, int least)
    {
        var screen = new PictureProbe().Screen;
        // The tiles exist.
        screen.Write("\ePq!4096~$");

        screen.WriteOnce(Encoding.ASCII.GetBytes(data));

        Assert.InRange(screen.Budget.Done, least, 2 * least);
    }

    [Fact]
    public void Taking_memory_counts_as_work()
    {
        var screen = new PictureProbe().Screen;

        screen.WriteOnce("\ePq"u8);
        Assert.Equal(1000, screen.Budget.Done);
        screen.WriteOnce("!4096@"u8);
        Assert.InRange(screen.Budget.Done, 64 * 2000, 64 * 2000 + 4096);
    }

    /// <summary>The size goes on for more than one tile below and beside the last painted one.</summary>
    [Fact]
    public void Tiles_without_painted_pixels_are_filled()
    {
        var picture = new PictureProbe().Send("#0;2;0;100;0\"1;1;200;300#1;2;100;0;0@", "").Picture;

        var pixels = PictureProbe.Pixels(picture);

        Assert.Equal(200 * 300, pixels.Length);
        Assert.Equal(0xFFFF_0000, pixels[0]);
        Assert.All(pixels.Skip(1), pixel => Assert.Equal(0xFF00_FF00, pixel));
    }

    [Fact]
    public void Copying_needs_room_for_all_pixels()
    {
        var picture = new PictureProbe().Send("\"1;1;3;2@").Picture;
        var pixels = new uint[8];
        Array.Fill(pixels, 7u);

        Assert.Throws<ArgumentOutOfRangeException>(() => picture.CopyTo(new uint[5]));
        picture.CopyTo(pixels);

        Assert.Equal([0xFF33_CC33, 0, 0, 0, 0, 0, 7, 7], pixels);
    }

    /// <summary>
    /// The bytes that one write allocates, after a first one. The runtime at times charges a thread up to
    /// 8 KB that the write did not take; the least of five writes leaves that out.
    /// </summary>
    private static long Allocated(PictureProbe probe, byte[] output)
    {
        probe.Screen.Write(output);
        var allocated = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            probe.Screen.Write(output);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return allocated;
    }

    private static (int, int) Size(string data)
    {
        var picture = new PictureProbe().Send(data).Picture;
        return (picture.Width, picture.Height);
    }
}
