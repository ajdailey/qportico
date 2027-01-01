using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.View;

public sealed class PictureChoiceTests
{
    private static readonly FakePicture _first = new(1, 1, CellPixels.Standard);

    private static readonly FakePicture _second = new(1, 1, CellPixels.Standard);

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(4, 2, true)]
    [InlineData(1, 1, false)]
    [InlineData(5, 1, false)]
    [InlineData(2, 0, false)]
    [InlineData(2, 3, false)]
    public void A_cell_of_a_place_has_its_picture(int column, int row, bool isInside) =>
        Assert.Same(
            isInside ? _first : null,
            PictureChoice.At(Frame(new PicturePlace(_first, 2, 1, 3, 2, 0, 0)), column, row)
        );

    [Fact]
    public void An_empty_frame_is_no_picture()
    {
        Assert.Null(PictureChoice.At(Frame(new PicturePlace(null, 0, 0, 1, 1, 0, 0)), 0, 0));
        Assert.Null(PictureChoice.Lowest(Frame(new PicturePlace(null, 0, 0, 1, 1, 0, 0))));
        Assert.Null(PictureChoice.At(null, 0, 0));
        Assert.Null(PictureChoice.Lowest(null));
    }

    [Fact]
    public void The_one_that_reaches_lowest_counts_and_then_the_one_furthest_right()
    {
        // The upper one starts first and ends last.
        Assert.Same(
            _first,
            PictureChoice.Lowest(
                Frame(
                    new(_first, 0, 0, 1, 9, 0, 0),
                    new(_second, 5, 3, 1, 2, 0, 0),
                    new(null, 0, 20, 1, 1, 0, 0)
                )
            )
        );
        Assert.Same(
            _second,
            PictureChoice.Lowest(
                Frame(new PicturePlace(_second, 5, 1, 2, 4, 0, 0), new(_first, 0, 3, 3, 2, 0, 0))
            )
        );
    }

    private static TerminalFrame Frame(params PicturePlace[] places) =>
        new(
            new TerminalSize(80, 25),
            default,
            default,
            default,
            default,
            0,
            0,
            false,
            TerminalModes.None
        )
        {
            Pictures = [.. places],
        };
}
