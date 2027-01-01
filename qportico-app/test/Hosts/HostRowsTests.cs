using System.Globalization;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Tests.Hosts;

public sealed class HostRowsTests
{
    private static readonly HostList _list = HostList
        .Empty.With(new HostGroup("g1", "web"))
        .With(new HostGroup("g2", "Databases") { Settings = new HostSettings("admin") })
        .With(new HostGroup("g3", "Nothing yet"))
        .With(new SavedHost("a", "zeta", "10.0.0.7") { GroupId = "g2" })
        .With(new SavedHost("b", "Alpha", "a.example") { GroupId = "g2", IsFavorite = true })
        .With(new SavedHost("c", "Front", "f.example") { GroupId = "g1" })
        .With(new SavedHost("d", "Lone", "l.example") { GroupId = "gone" });

    private static readonly HostRowSources _sources = new(_list)
    {
        Config = ["gate", "Backup"],
        Recent =
        [
            new RecentHost(new Destination("l.example", null), "d", default),
            new RecentHost(new Destination("old.example", "ann"), "deleted", default),
        ],
        Sessions = new Dictionary<string, int> { ["b"] = 2 },
    };

    [Fact]
    public void Groups_and_hosts_come_by_name()
    {
        Assert.Equal(
            """
            [:favorites 1]
            Alpha (2)
            [Databases 2]
            Alpha (2)
            zeta
            [Nothing yet 0]
            [web 1]
            Front
            [:none 1]
            Lone !Group
            [:config 2]
            Backup
            gate
            [:recent 2]
            recent Lone
            recent old.example
            """,
            Show("")
        );
    }

    [Theory]
    [InlineData("ALPHA", "[:favorites 1]|Alpha (2)|[Databases 1]|Alpha (2)")]
    [InlineData("admin 10.0", "[Databases 1]|zeta")]
    [InlineData("data zeta", "[Databases 1]|zeta")]
    [InlineData("gate", "[:config 1]|gate")]
    [InlineData("ann", "[:recent 1]|recent old.example")]
    [InlineData("zeta alpha", "")]
    [InlineData("z*", "")]
    public void Each_word_of_a_search_is_in_a_hit(string search, string rows) =>
        Assert.Equal(rows.Replace('|', '\n'), Show(search));

    [Fact]
    public void A_closed_group_opens_for_a_hit()
    {
        var closed = _sources with
        {
            Closed = new HashSet<string> { "g2", ":favorites" },
        };

        Assert.DoesNotContain("zeta", Show("", closed), StringComparison.Ordinal);
        Assert.Contains("[Databases 2]", Show("", closed), StringComparison.Ordinal);
        Assert.Contains("zeta", Show("zeta", closed), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_row_has_a_key_of_its_own()
    {
        var rows = HostRows.Of(_sources, new HostSearch(""));

        Assert.Equal(rows.Count, rows.Select(row => row.Key).Distinct().Count());
    }

    [Fact]
    public void A_configuration_file_that_cannot_be_used_gives_one_row()
    {
        var failure = new ConfigException(ConfigProblem.Damaged, "config", 3, "mock");
        var sources = new HostRowSources(HostList.Empty) { ConfigFailure = failure };

        var rows = HostRows.Of(sources, new HostSearch(""));

        Assert.Equal([new GroupRow(":config", null, 0, true), new ConfigFailureRow(failure)], rows);
        Assert.Empty(HostRows.Of(sources, new HostSearch("x")));
        Assert.Empty(HostRows.Of(new HostRowSources(HostList.Empty), new HostSearch("")));
    }

    private static string Show(string search, HostRowSources? sources = null) =>
        string.Join('\n', HostRows.Of(sources ?? _sources, new HostSearch(search)).Select(Show));

    private static string Show(HostRow row) =>
        row switch
        {
            GroupRow group => string.Create(
                CultureInfo.InvariantCulture,
                $"[{group.Group?.Name ?? group.Key} {group.Count}]"
            ),
            SavedRow host => host.Saved.Host.Name
                + (host.Sessions > 0 ? $" ({host.Sessions})" : "")
                + (host.Saved.Flaws == HostFlaws.None ? "" : $" !{host.Saved.Flaws}"),
            ConfigRow config => config.Name,
            RecentRow recent => "recent " + (recent.Saved?.Host.Name ?? recent.Recent.Typed.Host),
            _ => $"{row}",
        };
}
