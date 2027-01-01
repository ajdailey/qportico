using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests;

/// <summary>Pictures through the contract.</summary>
public sealed class PictureTests : ContractTests
{
    /// <summary>2 by 2 cells of 10 by 20 pixels.</summary>
    private const string Picture = "\ePq#1;2;100;0;0#1!20~-!20~-!20~-!20~-!20~-!20~\e\\";

    [Fact]
    public void Text_after_a_picture_shows_and_a_frame_agrees_with_its_cells()
    {
        using var terminal = Create();

        var frame = terminal.Write($"a{Picture}\e[5;1Hb").Frame;

        Assert.Equal("a||||b", terminal.Screen());
        for (var row = 0; row < frame.Size.Rows; row++)
        {
            for (var column = 0; column < frame.Size.Columns; column++)
            {
                var isInPlace = frame.Pictures.Any(place =>
                    column >= place.Column
                    && column < place.Column + place.Columns
                    && row >= place.Row
                    && row < place.Row + place.Rows
                );
                var cell = frame.Row(row)[column];
                Assert.Equal(isInPlace, cell.Style.HasFlag(TerminalStyle.Picture));
                Assert.True(!isInPlace || cell.Text == null);
            }
        }
    }

    [Fact]
    public void Without_the_setting_a_picture_leaves_no_trace()
    {
        using var terminal = Create();
        terminal.Emulator.SetPictures(false);

        terminal.Write($"a{Picture}b\ePq~");

        Assert.Equal("ab||||", terminal.Screen());
        Assert.Empty(terminal.Frame.Pictures);
        Assert.False(terminal.Emulator.ReceivingPicture);
        Assert.Equal("", terminal.TakeReplies());
        Assert.DoesNotContain(";4;", terminal.Write("\e\\\e[c").TakeReplies());
        Assert.Equal("", terminal.Write("\e[14t\e[16t\e[?1;1S\e[?2;1S").TakeReplies());
    }

    /// <summary>What a program is told, and what a frame then shows, belong together.</summary>
    [Fact]
    public void A_version_shows_pictures_if_it_claims_them()
    {
        using var terminal = Create();
        terminal.Emulator.SetCellPixels(new CellPixels(8, 16));

        var claims = terminal.Write("\e[c").TakeReplies().Contains(";4;", StringComparison.Ordinal);
        var asks = terminal.Write("\e[14t\e[16t\e[?1;1S").TakeReplies();
        terminal.Write(Picture + "\ePq~");

        Assert.Equal(claims ? "\e[4;80;160t\e[6;16;8t\e[?1;0;256S" : "", asks);
        Assert.Equal(claims, !terminal.Frame.Pictures.IsEmpty);
        Assert.Equal(claims, terminal.Emulator.ReceivingPicture);
        Assert.True(claims);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(int.MinValue, int.MaxValue)]
    public void Any_size_of_a_cell_is_accepted(int width, int height)
    {
        using var terminal = Create();

        terminal.Emulator.SetCellPixels(new CellPixels(width, height));

        Assert.Equal("x||||", terminal.Write($"{Picture}\e[2J\e[Hx").Screen());
    }
}
