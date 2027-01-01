using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>
/// Styles that xterm does not have, and single steps; <see cref="RecordedCasesTests"/> has the rest.
/// </summary>
public sealed class SgrReaderTests
{
    [Theory]
    [InlineData("1;2", "0;1;2")]
    [InlineData("1;2;3;4;5;7;8;9;21;53", "0;1;4;5;7;8;2;3;9;21;53")]
    [InlineData("1;2;3;4;5;7;8;9;21;53;22;23;24;25;27;28;29;55", "0")]
    [InlineData("1;2;3;4:3;6;7;8;9;21;53;31;42;0", "0")]
    [InlineData("1;4;", "0")]
    [InlineData("6", "0;5")]
    [InlineData("4:3", "0;4:3")]
    [InlineData("4:4", "0;4:4")]
    [InlineData("4:5", "0;4:5")]
    [InlineData("4:5;4:3", "0;4:3")]
    [InlineData("4:3;4", "0;4")]
    [InlineData("4:3;4:1", "0;4")]
    [InlineData("4:3;4:2", "0;21")]
    [InlineData("4:2;4:3", "0;4:3")]
    [InlineData("4:3;21", "0;4:3;21")]
    [InlineData("4:3;21;4:0", "0")]
    [InlineData("4:3;4:6", "0;4:3")]
    [InlineData("4:", "0")]
    [InlineData("1;4;24", "0;1")]
    [InlineData("4:3;24;4", "0;4")]
    [InlineData("1:2", "0")]
    [InlineData("0:1", "0")]
    [InlineData("10;11;20;26;50;54;56;60;99;108;65535;1", "0;1")]
    [InlineData("30;47", "0;30;47")]
    [InlineData("37;40", "0;37;40")]
    [InlineData("90;107", "0;90;107")]
    [InlineData("97;100", "0;97;100")]
    [InlineData("31;42;39", "0;42")]
    [InlineData("31;42;49", "0;31")]
    [InlineData("38;5;15;48;5;16", "0;97;48:5:16")]
    [InlineData("38;5;255;48;5;256", "0;38:5:255")]
    [InlineData("38;5;65535;4", "0;4")]
    [InlineData("38;2;255;0;0;48;2;0;256;0;1", "0;1;38:2::255:0:0")]
    [InlineData("38:5:9;48:5:300", "0;91")]
    [InlineData("38:2::1:2:3:9;1", "0;1;38:2::1:2:3")]
    [InlineData("38:2:1:2;1", "0;1")]
    [InlineData("38:2:9:9:1:300", "0")]
    [InlineData("38:3:1:2:3:4;1", "0;1")]
    [InlineData("38", "0")]
    [InlineData("1;38", "0;1")]
    [InlineData("38;2", "0;38:2::0:0:0")]
    [InlineData("38;2;7", "0;38:2::7:0:0")]
    [InlineData("58;5;1;58:5:2;58:2::1:2:3;58;2;1;1;1;3", "0;3;58:2::1:1:1")]
    [InlineData("58;5;1", "0;58:5:1")]
    [InlineData("31;42;58:5:15", "0;31;42;58:5:15")]
    [InlineData("4;58;5;1;59", "0;4")]
    [InlineData("4;58;5;1;0", "0")]
    [InlineData("59;3", "0;3")]
    // The rest of a parameter after a color counts as single values, a further color included.
    [InlineData("38;5;1:48;5;2", "0;31;42")]
    [InlineData("38;5;1:4:3", "0;4;3;31")]
    public void Styles_are_as_reported(string values, string report)
    {
        var screen = new TestScreen().Write($"\e[{values}m\eP$qm\e\\");

        Assert.Equal($"\eP1$r{report}m\e\\", screen.TakeReplies());
    }

    [Fact]
    public void The_link_is_no_part_of_the_style()
    {
        var style = new CellStyle(1, 2, 3, 4);

        Assert.Equal(new CellStyle(0, 0, 0, 4), SgrReader.Apply(style, default));
        Assert.Equal(new CellStyle(0, 0, 0, 4), SgrReader.Apply(style, new([0], [0])));
    }

    /// <summary>The time does not grow with the square of the number of parameters.</summary>
    [Fact]
    public void The_longest_sequence_is_read_to_its_end()
    {
        var values = string.Concat(Enumerable.Repeat("38:5:1;", 145));

        var screen = new TestScreen().Write($"\e[{values}4m\eP$qm\e\\");

        Assert.Equal("\eP1$r0;4;31m\e\\", screen.TakeReplies());
    }
}
