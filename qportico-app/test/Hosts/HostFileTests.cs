using System.Text;
using QPortico.App.Hosts;

namespace QPortico.App.Tests.Hosts;

/// <summary>What the content of <c>hosts.json</c> gives, damage included.</summary>
public sealed class HostFileTests : IDisposable
{
    private const string _good = """{"id":"b","name":"Fine","address":"fine.example"}""";

    private readonly HostsFixture _hosts = new();

    public void Dispose() => _hosts.Dispose();

    [Fact]
    public void Without_a_file_the_list_is_empty_and_usable()
    {
        var file = _hosts.Started().Current;

        Assert.Equal(HostFileState.Usable, file.State);
        Assert.Empty(file.List.Hosts);
        Assert.Empty(_hosts.Files);
    }

    [Fact]
    public async Task What_is_saved_is_read_again()
    {
        var group = new HostGroup("g1", "Databases") { Settings = new HostSettings("admin") };
        var host = new SavedHost("h1", "Database, main \u05D0\u00E9", "db.internal.example")
        {
            GroupId = "g1",
            IsFavorite = true,
            Settings = new HostSettings(Port: 2222),
        };

        Assert.Equal(
            HostSave.Saved,
            await _hosts.Started().UpdateAsync(list => list.With(group).With(host))
        );

        var list = _hosts.Started().Current.List;
        Assert.Equal([group], list.Groups);
        Assert.Equal([host], list.Hosts);
        Assert.Equal(HostFlaws.None, list.FlawsOf(host));
    }

    [Theory]
    [InlineData("")]
    [InlineData("no JSON")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":"1"}""")]
    [InlineData("""{"version":0}""")]
    [InlineData("""{"version":1,"version":1}""")]
    [InlineData("""{"version":1,"hosts":{}}""")]
    [InlineData("""{"version":1,"hosts":[{"id":"a","id":"b"}]}""")]
    [InlineData("""{"version":1,"hosts":[],}""")]
    [InlineData("""{"version":1,"\ud800":1}""")]
    [InlineData("""{"version":1,"hosts":[{"settings":{"\ud800":1}}]}""")]
    [InlineData("""{"version":1,"x":[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]}""")]
    public async Task A_damaged_file_is_not_used_and_nothing_is_saved_over_it(string text)
    {
        File.WriteAllText(_hosts.HostsPath, text);
        var store = _hosts.Started();

        Assert.Equal(HostFileState.Damaged, store.Current.State);
        Assert.Equal(HostSave.Unusable, await store.UpdateAsync(list => list.With(Host("a"))));
        Assert.Equal(text, File.ReadAllText(_hosts.HostsPath));
    }

    [Fact]
    public async Task A_new_list_keeps_the_damaged_file_beside_it()
    {
        File.WriteAllText(_hosts.HostsPath, "flagword");
        var store = _hosts.Started();

        Assert.True(await store.StartNewAsync());

        Assert.Equal(HostFileState.Usable, store.Current.State);
        var aside = Assert.Single(_hosts.Files);
        Assert.Matches(@"^hosts\.json\..+\.invalid$", aside);
        Assert.Equal(
            "flagword",
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(_hosts.HostsPath)!, aside))
        );
        Assert.Equal(HostSave.Saved, await store.UpdateAsync(list => list.With(Host("a"))));
    }

    [Fact]
    public async Task A_file_of_a_newer_version_is_neither_used_nor_changed()
    {
        const string text = """{"version":2,"hosts":[{"id":"a","name":"A","address":"a"}]}""";
        File.WriteAllText(_hosts.HostsPath, text);
        var store = _hosts.Started();

        Assert.Equal(HostFileState.Newer, store.Current.State);
        Assert.Empty(store.Current.List.Hosts);
        Assert.Equal(HostSave.Unusable, await store.UpdateAsync(list => list.With(Host("a"))));
        Assert.Equal(text, File.ReadAllText(_hosts.HostsPath));
    }

    [Theory]
    [InlineData("""{"id":"a","address":"a.example"}""", HostFlaws.Name)]
    [InlineData("""{"id":"a","name":"x\u202Ey","address":"a.example"}""", HostFlaws.Name)]
    [InlineData("""{"id":"a","name":"\ud800","address":"a.example"}""", HostFlaws.Name)]
    [InlineData("""{"id":"a","name":"me:flagword@a","address":"a.example"}""", HostFlaws.Name)]
    [InlineData("""{"id":"a","name":"A"}""", HostFlaws.Address)]
    [InlineData("""{"id":"a","name":"A","address":"-oProxyCommand=x"}""", HostFlaws.Address)]
    [InlineData("""{"id":"a","name":"A","address":"a","group":7}""", HostFlaws.Group)]
    [InlineData("""{"id":"a","name":"A","address":"a","group":"gone"}""", HostFlaws.Group)]
    [InlineData("""{"id":"a","name":"A","address":"a","group":"damaged"}""", HostFlaws.Group)]
    [InlineData("""{"id":"a","name":"A","address":"a","favorite":"yes"}""", HostFlaws.Other)]
    [InlineData("""{"id":"a","name":"A","address":"a","settings":[]}""", HostFlaws.Other)]
    [InlineData("""{"id":"a","name":"A","address":"a","settings":{"user":1}}""", HostFlaws.User)]
    [InlineData(
        """{"id":"a","name":"A","address":"a","settings":{"user":"a:BLOCKTERM"}}""",
        HostFlaws.User
    )]
    [InlineData("""{"id":"a","name":"A","address":"a","settings":{"port":0}}""", HostFlaws.Port)]
    [InlineData("""{"id":"a","name":"A","address":"a","settings":{"port":"22"}}""", HostFlaws.Port)]
    [InlineData("""{"id":"a","kind":"serial","name":"A","address":"a"}""", HostFlaws.Kind)]
    [InlineData("7", HostFlaws.Other | HostFlaws.Name | HostFlaws.Address)]
    public async Task A_damaged_host_is_marked_and_stays_as_it_is(string entry, HostFlaws flaws)
    {
        var list = _hosts.Read(
            $"{entry},{_good}",
            """{"id":"damaged","name":"Group","settings":{"port":-1}}"""
        );

        Assert.Equal(flaws, list.FlawsOf(list.Hosts[0]));
        Assert.Equal(HostFlaws.None, list.FlawsOf(list.Hosts[1]));
        Assert.Equal(
            HostSave.Saved,
            await _hosts.Started().UpdateAsync(now => now.With(Host("new")))
        );
        // A missing group is no damage of the host, so its entry is written like any other.
        var expected = list.Hosts[0].Flaws == HostFlaws.None ? "\"group\": " : entry;
        Assert.Contains(expected, File.ReadAllText(_hosts.HostsPath), StringComparison.Ordinal);
        Assert.DoesNotContain("BLOCKTERM", _hosts.Log.Text, StringComparison.Ordinal);
    }

    /// <summary>A newer version can have written them, and this one must not take them out.</summary>
    [Fact]
    public async Task Unknown_keys_survive_every_change()
    {
        _hosts.Write(
            """
            {"id":"a","name":"A","address":"a","group":"g","settings":{"port":7,"in host":{"x":[1,"flagword"]}},
             "exceptions":{"mock":true}}
            """,
            """{"id":"g","name":"G","settings":{"in group":null,"in host":2},"beside":1.50}""",
            ""","top":"level" """
        );
        var store = _hosts.Started();

        await store.UpdateAsync(list => list.With(list.Hosts[0] with { Name = "B" }));
        await store.UpdateAsync(list => list.With(list.Groups[0] with { Name = "H" }));

        var text = Compact(File.ReadAllText(_hosts.HostsPath));
        Assert.Contains("\"inhost\":{\"x\":[1,\"flagword\"]}", text, StringComparison.Ordinal);
        Assert.Contains("\"exceptions\":{\"mock\":true}", text, StringComparison.Ordinal);
        Assert.Contains("\"ingroup\":null", text, StringComparison.Ordinal);
        Assert.Contains("\"beside\":1.50", text, StringComparison.Ordinal);
        Assert.Contains("\"top\":\"level\"", text, StringComparison.Ordinal);
        Assert.Contains("6 keys have no effect", _hosts.Log.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", _hosts.Log.Text, StringComparison.Ordinal);

        // The host gets those of its group as well, and its own stay.
        await store.UpdateAsync(list => list.Without(list.Groups[0]));

        text = Compact(File.ReadAllText(_hosts.HostsPath));
        Assert.Contains("\"ingroup\":null", text, StringComparison.Ordinal);
        Assert.Contains("\"inhost\":{\"x\":[1,\"flagword\"]}", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"inhost\":2", text, StringComparison.Ordinal);
    }

    /// <summary>Two entries with one id would be one host for a tab or a recent host.</summary>
    [Fact]
    public void Each_entry_has_an_id_of_its_own_that_stays()
    {
        const string hosts = """
            {"id":"a","name":"A","address":"a"},{"id":"a","name":"B","address":"b"},
            {"name":"C","address":"c"},{"name":"C","address":"c"},{"id":":none","name":"D","address":"d"}
            """;

        var ids = _hosts.Read(hosts).Hosts.Select(host => host.Id).ToList();

        Assert.Equal(5, ids.Distinct().Count());
        Assert.Equal("a", ids[0]);
        Assert.DoesNotContain(":none", ids);
        Assert.Equal(ids, _hosts.Read(hosts).Hosts.Select(host => host.Id));
    }

    [Fact]
    public async Task The_limits_hold_for_the_file_and_for_a_change()
    {
        var hosts = Enumerable.Range(0, HostRules.MostHosts).Select(i => Host($"h{i}")).ToList();
        var store = _hosts.Started();
        Assert.Equal(HostSave.Saved, await store.UpdateAsync(_ => new HostList([], hosts)));

        Assert.Equal(HostSave.Full, await store.UpdateAsync(list => list.With(Host("more"))));

        Assert.Equal(HostRules.MostHosts, _hosts.Started().Current.List.Hosts.Count);
        _hosts.Write(string.Join(',', Enumerable.Repeat("""{"name":"A","address":"a"}""", 5_001)));
        Assert.Equal(HostFileState.Damaged, _hosts.Started().Current.State);
        File.WriteAllText(
            _hosts.HostsPath,
            """{"version":1}""" + new string(' ', HostRules.LongestFile)
        );
        Assert.Equal(HostFileState.Damaged, _hosts.Started().Current.State);
    }

    [Fact]
    public void A_mark_in_front_of_the_file_does_no_harm()
    {
        _hosts.Write(_good);
        var text = File.ReadAllText(_hosts.HostsPath);
        File.WriteAllText(_hosts.HostsPath, text, new UTF8Encoding(true));

        Assert.Single(_hosts.Started().Current.List.Hosts);
    }

    /// <summary>The message of the parser quotes the file, and the log must not.</summary>
    [Fact]
    public void The_log_names_the_line_of_the_damage_and_no_text_of_it()
    {
        File.WriteAllText(_hosts.HostsPath, "{\n\"version\":1,\n\"BLOCKTERM\" \"flagword\"}");

        Assert.Equal(HostFileState.Damaged, _hosts.Started().Current.State);

        Assert.Contains("line 3 is damaged", _hosts.Log.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("BLOCKTERM", _hosts.Log.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", _hosts.Log.Text, StringComparison.Ordinal);
    }

    /// <summary>A damaged byte gives a usable list, a damaged one, or a newer one, and never another failure.</summary>
    [Fact]
    public async Task Random_damage_never_loses_the_file()
    {
        _hosts.Write(
            """{"id":"a","name":"A","address":"a","group":"g","favorite":true,"settings":{"user":"u","port":7}}""",
            """{"id":"g","name":"G","settings":{"user":"\u00e9"}}""",
            ""","more":{"x":[1]}"""
        );
        var good = File.ReadAllBytes(_hosts.HostsPath);
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var round = 0; round < 400; round++)
        {
            var bytes = good.ToArray();
            for (var change = random.Next(1, 4); change > 0; change--)
            {
                bytes[random.Next(bytes.Length)] = random.Bytes(1)[0];
            }
            bytes = bytes[..random.Next(bytes.Length / 2, bytes.Length + 1)];
            File.WriteAllBytes(_hosts.HostsPath, bytes);

            var store = _hosts.Started();
            var result = await store.UpdateAsync(list => list.With(Host("new")));

            if (store.Current.State == HostFileState.Usable)
            {
                Assert.Equal(HostSave.Saved, result);
                Assert.NotNull(_hosts.Started().Current.List.Find("new"));
            }
            else
            {
                Assert.Equal(HostSave.Unusable, result);
                Assert.Equal(bytes, File.ReadAllBytes(_hosts.HostsPath));
            }
        }
    }

    private static SavedHost Host(string id) => new(id, $"Host {id}", $"{id}.example");

    private static string Compact(string text) =>
        string.Concat(text.Where(each => !char.IsWhiteSpace(each)));
}
