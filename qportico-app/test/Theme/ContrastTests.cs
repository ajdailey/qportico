using QPortico.App.Theme;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Theme;

public sealed class ContrastTests
{
    private static readonly Rgb _white = new(0xffffff);
    private static readonly Rgb _black = new(0);

    /// <summary>A light and a dark pair of backgrounds with every kind of color.</summary>
    [Theory]
    [InlineData(0xffd800)]
    [InlineData(0x00006b)]
    [InlineData(0x0078d7)]
    [InlineData(0xffffff)]
    [InlineData(0x000000)]
    public void A_text_is_readable_on_every_background(int color)
    {
        foreach (var grounds in new Rgb[][] { [_white, new(0xf2f2f2)], [_black, new(0x2b2b2b)] })
        {
            var text = Contrast.Readable(new Rgb(color), grounds);

            Assert.All(grounds, ground =>
                Assert.True(Contrast.Between(text, ground) >= Contrast.Text)
            );
        }
    }

    [Fact]
    public void A_color_that_is_clear_enough_stays() =>
        Assert.Equal(new Rgb(0x00006b), Contrast.Readable(new Rgb(0x00006b), _white));

    /// <summary>A text that lets the background through needs more of a step.</summary>
    [Fact]
    public void A_background_moves_until_each_text_is_readable()
    {
        var ground = Contrast.Ground(new Rgb(0x808080), _white, (_black, 1), (_black, 0.7));

        var faint = Contrast.Over(_black, ground, 0.7);
        Assert.True(Contrast.Between(faint, ground) >= Contrast.Text);
        Assert.Equal(new Rgb(0x808080), Contrast.Ground(new Rgb(0x808080), _white, (_black, 1)));
    }

    [Fact]
    public void A_color_lets_the_background_through_by_its_opacity()
    {
        Assert.Equal(_white, Contrast.Over(_black, _white, 0));
        Assert.Equal(_black, Contrast.Over(_black, _white, 1));
        Assert.Equal(new Rgb(0x807f7f), Contrast.Over(new Rgb(0x010000), new(0xfffefe), 0.5));
    }

    [Fact]
    public void The_text_on_a_color_is_white_where_it_can_be_read()
    {
        Assert.Equal(_white, Contrast.On(new Rgb(0x00006b)));
        Assert.Equal(_black, Contrast.On(new Rgb(0xffd800)));
    }
}
