using QPortico.Core.Terminal;

namespace QPortico.Core.Tests.Terminal;

public sealed class RgbTests
{
    [Theory]
    [InlineData(0x000000, 0)]
    [InlineData(0xFFFFFF, 1)]
    [InlineData(0xFF0000, 0.2126)]
    [InlineData(0x00FF00, 0.7152)]
    [InlineData(0x0000FF, 0.0722)]
    [InlineData(0x0A0A0A, 0.00304)]
    [InlineData(0x767676, 0.18116)]
    public void Luminance_weighs_the_linear_parts(int color, double luminance) =>
        Assert.Equal(luminance, new Rgb(color).Luminance, 0.00001);
}
