using QPortico.Core.Terminal;

namespace QPortico.Core.Tests.Terminal;

/// <summary>The limits of a cell and the pixels of a screen.</summary>
public sealed class CellPixelsTests
{
    [Theory]
    [InlineData(10, 20, 10, 20)]
    [InlineData(4, 256, 4, 256)]
    [InlineData(3, 257, 4, 256)]
    [InlineData(0, 0, 4, 4)]
    [InlineData(int.MinValue, int.MaxValue, 4, 256)]
    public void A_size_is_limited(int width, int height, int limitedWidth, int limitedHeight) =>
        Assert.Equal(new(limitedWidth, limitedHeight), new CellPixels(width, height).Limited());

    /// <summary>A size can stand in a log line or a message.</summary>
    [Fact]
    public void A_size_has_a_text() =>
        Assert.Equal("CellPixels { Width = 10, Height = 20 }", CellPixels.Standard.ToString());

    [Theory]
    [InlineData(10, 20, 800, 480)]
    [InlineData(int.MaxValue, 1, 20_480, 96)]
    [InlineData(0, 20, 320, 480)]
    // The default value is unknown, not the smallest cell.
    [InlineData(0, 0, 0, 0)]
    public void A_screen_has_the_pixels_of_its_cells(int width, int height, int all, int allRows) =>
        Assert.Equal((all, allRows), new CellPixels(width, height).Of(new TerminalSize(80, 24)));

    [Fact]
    public void A_screen_fits_the_16_bits_of_a_terminal() =>
        Assert.Equal((65_535, 65_535), new CellPixels(66, 256).Of(new TerminalSize(1000, 1000)));
}
