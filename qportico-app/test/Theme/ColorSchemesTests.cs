using QPortico.App.Theme;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Theme;

public sealed class ColorSchemesTests
{
    [Fact]
    public void The_ids_and_their_order_match_the_other_programs() =>
        Assert.Equal(
            [
                "light",
                "dark",
                "sandstone",
                "nightwater",
                "garden-light",
                "garden-dark",
                "legal-pad",
                "paper",
                "midnight",
                "phosphor",
                "graphite",
            ],
            ColorSchemes.All.Select(scheme => scheme.Id)
        );

    [Fact]
    public void Text_and_all_16_colors_have_a_contrast_of_4_5()
    {
        foreach (var scheme in ColorSchemes.All)
        {
            var colors = scheme.Terminal;
            Assert.Equal(16, colors.Palette.Distinct().Count());
            foreach (var color in colors.Palette.Append(colors.Foreground))
            {
                Assert.True(
                    Contrast.Between(color, colors.Background) >= 4.5,
                    $"{scheme.Id} {color.Value:x6}"
                );
            }
            Assert.True(Contrast.Between(scheme.SelectionText, scheme.Selection) >= 4.5, scheme.Id);
        }
    }

    [Theory]
    [InlineData("follow", false, "light")]
    [InlineData("follow", true, "dark")]
    [InlineData("paper", true, "paper")]
    public void A_named_scheme_stays_and_follow_takes_the_mode(string id, bool dark, string used) =>
        Assert.Equal(used, ColorSchemes.Find(id, dark).Id);

    [Fact]
    public void Contrast_is_the_WCAG_ratio() =>
        Assert.Equal(21, Contrast.Between(new Rgb(0), new Rgb(0xffffff)), 3);
}
