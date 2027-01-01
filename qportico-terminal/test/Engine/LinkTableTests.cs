using System.Text;
using QPortico.Terminal.Engine;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The size of the link table, its sweeps and their work.</summary>
public sealed class LinkTableTests
{
    private static string Open(string address) => $"\e]8;;{address}\e\\";

    private static string Link(TestScreen screen, int column) =>
        LinkTests.Link(screen, screen.Screen.Rows[0], column);

    [Fact]
    public void An_equal_link_is_stored_once()
    {
        var table = new LinkTable();

        var (one, two) = (table.Add("x:1"u8), table.Add("x:2"u8));

        Assert.NotEqual(one, two);
        Assert.Equal((one, two), (table.Add("x:1"u8), table.Add("x:2"u8)));
        Assert.Equal((2, 6), (table.Count, table.Bytes));
        Assert.Equal("x:2"u8, table.Read(two));
    }

    /// <summary>
    /// Rows that come back from the scrollback use this way. A link another row needs must stay, so
    /// nothing is freed.
    /// </summary>
    [Fact]
    public void A_full_table_takes_no_new_link_and_frees_none()
    {
        var table = new LinkTable(capacity: 3);
        uint[] numbers = [table.Add("1"u8), table.Add("2"u8), table.Add("3"u8)];

        Assert.Equal(0u, table.Add("4"u8));

        uint[] again = [table.Add("1"u8), table.Add("2"u8), table.Add("3"u8)];
        Assert.Equal<uint>(numbers, again);
        Assert.Equal((3, 0), (table.Count, table.Sweeps));
    }

    [Fact]
    public void The_bytes_of_all_links_are_limited()
    {
        var table = new LinkTable();
        var link = new byte[2048];
        var added = 0;
        for (; added < 5000; added++)
        {
            BitConverter.TryWriteBytes(link, added);
            if (table.Add(link) == 0)
            {
                break;
            }
        }

        Assert.Equal(LinkTable.MostBytes / 2048, added);
        Assert.Equal(4 * 1024 * 1024, table.Bytes);
        Assert.NotEqual(0u, table.Add(link.AsSpan(0, 0)));
    }

    [Fact]
    public void A_sweep_frees_the_links_no_cell_uses()
    {
        var screen = new TestScreen(20, 2);
        for (var i = 0; i < LinkTable.Capacity; i++)
        {
            screen.Write($"\r{Open($"x:{i}")}a");
        }
        Assert.Equal((LinkTable.Capacity, 0), (screen.Links.Count, screen.Links.Sweeps));

        screen.Write($"{Open("x:new")}b");

        // The two cells use the last one before and the new one.
        Assert.Equal((2, 1), (screen.Links.Count, screen.Links.Sweeps));
        Assert.Equal(("x:16383", "x:new"), (Link(screen, 0), Link(screen, 1)));
        Assert.Equal("x:new".Length + "x:16383".Length, screen.Links.Bytes);
    }

    /// <summary>
    /// 24,000 cells and the table stand against 8 for each byte that came. The links here have no
    /// text, so only their own bytes count.
    /// </summary>
    [Fact]
    public void Endless_links_are_swept_seldom()
    {
        var screen = new TestScreen(200, 120);
        for (var i = 0; i < 200_000; i++)
        {
            screen.Write(Open($"{i:D6}"));
        }

        const int Received = 200_000 * 6;
        const int Steps = 200 * 120 + LinkTable.Capacity;
        Assert.InRange(
            screen.Links.Sweeps,
            Received / 6 / LinkTable.Capacity,
            1 + Received * Clusters.SweepPerCharacter / Steps
        );
        Assert.InRange(screen.Links.Count, 1, LinkTable.Capacity);
        // Numbers are used again, so the list of links does not grow with the output.
        Assert.InRange(screen.Screen.Style.Link, 1u, (uint)LinkTable.Capacity);
    }

    /// <summary>All cells of a screen with more cells than the table has links use their own.</summary>
    [Fact]
    public void A_table_that_stays_full_drops_links_and_keeps_text()
    {
        var screen = new TestScreen(200, 100, scrollback: 0);
        for (var i = 0; i < 19_999; i++)
        {
            screen.Write($"{Open($"{i:D6}")}a");
        }

        var linked = Enumerable
            .Range(0, 100)
            .SelectMany(line => Enumerable.Range(0, 200).Select(column => (line, column)))
            .Count(cell => screen.Screen.Rows[cell.line].StyleAt(cell.column).Link != 0);
        Assert.Equal(LinkTable.Capacity, linked);
        // Each of the links without room brings 7 of the 4,548 characters a sweep needs.
        Assert.InRange(screen.Links.Sweeps, 2, 1 + (19_999 - LinkTable.Capacity) * 7 / 4548 + 1);
        Assert.Equal(new string('a', 200), screen.Text.Split('|')[0]);
        Assert.Equal("-", LinkTests.Link(screen, screen.Screen.Rows[99], 198));

        // The links on the rows that scroll out make room, and the text pays for a sweep.
        screen.Write($"{Open("")}\e[50S\e[H{new string('b', 5000)}\e[H{Open("x:new")}b");
        Assert.Equal("x:new", Link(screen, 0));
    }

    /// <summary>A resize wraps rows of the scrollback again, whose links need room in the table.</summary>
    [Fact]
    public void A_new_size_makes_room_for_the_links_that_come_back()
    {
        var screen = new TestScreen(4, 2).Write(
            $"{Open("x:kept")}abcdef{Open("")}\r\n\r\n\r\n1\r\n2"
        );
        for (var i = 0; i < LinkTable.Capacity; i++)
        {
            screen.Write(Open($"{i}"));
        }
        screen.Write(Open(""));

        screen.Resize(6, 8);

        Assert.StartsWith("abcdef|", screen.Text, StringComparison.Ordinal);
        Assert.Equal("x:kept", Link(screen, 5));
        Assert.Equal(1, screen.Links.Count);
    }

    [Fact]
    public void Links_count_as_work()
    {
        var screen = new TestScreen(10, 10);
        screen.WriteOnce("\e]8;;x:y\e\\"u8);
        Assert.InRange(screen.Budget.Done, 100, 1000);

        for (var i = 1; i < LinkTable.Capacity; i++)
        {
            screen.Write(Open($"{i}"));
        }
        screen.WriteOnce("\e]8;;x:z\e\\"u8);
        Assert.InRange(screen.Budget.Done, LinkTable.Capacity, 2 * LinkTable.Capacity);
    }

    [Fact]
    public void A_repeated_link_allocates_nothing()
    {
        var output = Encoding.ASCII.GetBytes(
            string.Concat(Enumerable.Repeat($"{Open("http://a.example/")}ab{Open("")}\r", 200))
        );
        var screen = new TestScreen();
        screen.Write(output);

        // The runtime itself can allocate once, while it compiles; the table would each round.
        var allocated = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            screen.Write(output);
            allocated = Math.Min(allocated, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void Every_link_is_found_again()
    {
        var table = new LinkTable();
        var numbers = Enumerable
            .Range(0, LinkTable.Capacity)
            .Select(i => table.Add(Encoding.ASCII.GetBytes($"http://a/{i}")))
            .ToList();

        Assert.Equal(LinkTable.Capacity, numbers.Distinct().Count());
        Assert.DoesNotContain(0u, numbers);
        for (var i = 0; i < numbers.Count; i++)
        {
            Assert.Equal(numbers[i], table.Add(Encoding.ASCII.GetBytes($"http://a/{i}")));
        }
    }

    /// <summary>
    /// Each byte counts, up to the last one of the longest link. Of 2,334 random values of 32 bits,
    /// more than a few equal ones do not happen.
    /// </summary>
    [Fact]
    public void Links_that_differ_in_one_byte_have_different_hashes()
    {
        var link = new byte[LinkCommand.Longest];
        var hashes = new HashSet<int>();
        for (var at = 0; at < link.Length; at++)
        {
            link[at] = 0x80;
            hashes.Add(LinkTable.Hash(link));
            link[at] = 0;
        }

        Assert.InRange(hashes.Count, link.Length - 5, link.Length);
    }
}
