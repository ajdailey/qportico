using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

public sealed class ClustersTests
{
    /// <summary>A pair of a letter and a mark that no smaller number gives.</summary>
    private static string Pair(int number) =>
        $"{new Rune(0x4E00 + number / 100)}{(char)(0x300 + number % 100)}";

    [Fact]
    public void Equal_clusters_share_an_entry()
    {
        var screen = new TestScreen();

        for (var i = 0; i < 10_000; i++)
        {
            screen.Write("e\u0301\u0302");
        }

        Assert.Equal(2, screen.Screen.Clusters.Count);
        Assert.Equal(0, screen.Screen.Clusters.Sweeps);
    }

    [Fact]
    public void Every_cluster_reads_back_as_written_while_the_table_grows()
    {
        const int Columns = 1000;
        var screen = new TestScreen(Columns, 40);
        var rows = Enumerable
            .Range(0, 40)
            .Select(row =>
                string.Concat(Enumerable.Range(row * 500, 500).Select(i => Pair(i) + "\u0327"))
            )
            .ToArray();

        screen.Write(string.Concat(rows));

        Assert.Equal(40_000, screen.Screen.Clusters.Count);
        Assert.Equal(string.Join('|', rows), screen.Text.Replace("_", ""));
    }

    /// <summary>
    /// The screen holds few of the clusters, so a sweep frees the others and the marks stay.
    /// </summary>
    [Fact]
    public void Clusters_that_left_the_screen_make_room()
    {
        var screen = new TestScreen(4, 2, scrollback: 0);

        for (var i = 0; i < 3 * Clusters.Capacity; i++)
        {
            screen.Write(Pair(i));
            Assert.Equal(
                Pair(i),
                screen.Show(screen.Screen.Row.TextAt(screen.Screen.Column < 3 ? 0 : 2))
            );
        }

        Assert.InRange(screen.Screen.Clusters.Sweeps, 1, 3);
        Assert.InRange(screen.Screen.Clusters.Count, 1, Clusters.Capacity);
    }

    [Fact]
    public void A_sweep_keeps_what_both_screens_show()
    {
        var screen = new TestScreen(20, 2, scrollback: 0);
        screen.Write("e\u0301\u0302x漢\u0327\e[?47h\e[Ho\u0308\e[2;1H");
        for (var i = 0; screen.Screen.Clusters.Sweeps < 2; i++)
        {
            screen.Write($"\r{Pair(i)}");
        }
        Assert.StartsWith("o\u0308|", screen.Text, StringComparison.Ordinal);

        screen.Write("\e[?47l");

        Assert.StartsWith("e\u0301\u0302x漢\u0327_|", screen.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A screen can show more clusters than the table holds. Further marks are dropped, the letters
    /// stay, and a sweep, which looks at everything, runs only after enough output.
    /// </summary>
    [Fact]
    public void A_full_table_drops_marks_and_is_swept_seldom()
    {
        var screen = new TestScreen(1000, 200, scrollback: 0);
        var clusters = screen.Screen.Clusters;
        var output = new StringBuilder();
        for (var i = 0; i < 100_000; i++)
        {
            output.Append(Pair(i));
        }

        // Fills the screen once, so all entries are in use.
        screen.Write(output.ToString());

        Assert.Equal(Clusters.Capacity, clusters.Count);
        var rows = screen.Screen.Rows;
        Assert.Equal(Pair(0), screen.Show(rows[0].TextAt(0)));
        Assert.Equal(Pair(99_999)[..1], screen.Show(rows[199].TextAt(998)));
        // 200,000 cells and 65,536 entries stand against 8 per character.
        var most = 1 + 200_000L * Clusters.SweepPerCharacter / (200_000 + Clusters.Capacity);
        Assert.InRange(clusters.Sweeps, 1, most);

        screen.Write(
            "\e[2J\e[H" + string.Concat(Enumerable.Repeat("a", 40_000)) + "\r" + Pair(150_000)
        );
        Assert.Equal(Pair(150_000), screen.Show(screen.Screen.Row.TextAt(0)));
        Assert.InRange(clusters.Count, 1, 2);
    }

    /// <summary>4,096 characters of 16 marks each use every entry, so a sweep frees almost none.</summary>
    [Fact]
    public void A_small_screen_is_swept_as_seldom_as_the_table_is_large()
    {
        var screen = new TestScreen(128, 64, scrollback: 0);
        var clusters = screen.Screen.Clusters;
        for (var i = 0; i < 4096; i++)
        {
            screen.Write((char)(0x4E00 + i) + new string('\u0301', Clusters.MostMarks));
        }
        Assert.Equal((Clusters.Capacity, 0), (clusters.Count, clusters.Sweeps));

        for (var i = 0; i < 10_000; i++)
        {
            screen.Write($"\r{Pair(i)}");
        }

        // 20,000 characters came after the first of these sweeps.
        var most = 1 + 20_000 * Clusters.SweepPerCharacter / (128 * 64 + Clusters.Capacity);
        Assert.InRange(clusters.Sweeps, 1, most);
    }

    /// <summary>
    /// A lookup passes few entries for clusters in regular order. With
    /// this table 8 or 9 are usual, and 40 would need a hash that does not spread.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public void Neighboring_clusters_spread_over_the_table(int step)
    {
        var screen = new TestScreen(1, 1, scrollback: 0);
        var clusters = screen.Screen.Clusters;
        for (var i = 0; clusters.Count < Clusters.Capacity; i++)
        {
            var (letter, mark) = step == 1 ? (i / 100, i % 100) : (i % 600, i / 600);
            screen.Write($"\r{(char)(0x1400 + letter)}{(char)(0x300 + mark)}");
        }

        Assert.InRange(clusters.LongestChain, 1, 40);
    }

    [Fact]
    public void A_sweep_counts_as_work()
    {
        var screen = new TestScreen(1, 1, scrollback: 0);
        var clusters = screen.Screen.Clusters;
        for (var i = 0; clusters.Count < Clusters.Capacity; i++)
        {
            screen.Write($"\r{(char)(0x1400 + i / 100)}{(char)(0x300 + i % 100)}");
        }

        screen.WriteOnce("\re\u0301"u8);

        Assert.Equal((1, 1), (clusters.Sweeps, clusters.Count));
        Assert.InRange(screen.Budget.Done, Clusters.Capacity, 2 * Clusters.Capacity);
    }
}
