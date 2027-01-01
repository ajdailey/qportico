using QPortico.App.Hosts;
using QPortico.App.Tests.Connection;
using QPortico.Core.Logging;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Hosts;

/// <summary>Several programs, each with a store of its own, change one file.</summary>
public sealed class HostStoreTests : IDisposable
{
    private const string _folderName = "QPORTICO_TEST_HOSTS_FOLDER";
    private const string _writerName = "QPORTICO_TEST_HOSTS_WRITER";
    private const int _changes = 100;

    private static readonly SavedHost _host = new("a", "A", "a.example");

    private readonly HostsFixture _hosts = new();

    public void Dispose() => _hosts.Dispose();

    /// <summary>Runs only when named, by the test below, twice at the same time.</summary>
    [Fact(Explicit = true)]
    public async Task Changes_its_host()
    {
        var store = new HostStore(
            Environment.GetEnvironmentVariable(_folderName)!,
            OsTraits.Current,
            new TextLog(),
            new SecretNames(),
            TestSettings.Bound
        );
        var id = Environment.GetEnvironmentVariable(_writerName)!;
        for (var change = 0; change < _changes; change++)
        {
            var result = await store.UpdateAsync(list =>
            {
                var host = list.Find(id) ?? new SavedHost(id, id, "host.example");
                return list.With(host with { Name = host.Name + "+" });
            });
            Assert.Equal(HostSave.Saved, result);
        }
    }

    [Fact]
    public async Task Every_change_of_two_processes_stays()
    {
        string[] writers = ["a", "b"];

        var ends = await Task.WhenAll(
            writers.Select(writer =>
                ChildTest.RunAsync(
                    typeof(HostStoreTests),
                    nameof(Changes_its_host),
                    [
                        (_folderName, _hosts.Folder),
                        (_writerName, writer),
                        .. ChildTest.Temporary(_hosts.Folder),
                    ]
                )
            )
        );

        Assert.All(ends, end => Assert.True(end.Code == 0, end.Text));
        Assert.Equal(
            writers.Select(writer => writer + new string('+', _changes)),
            _hosts
                .Started()
                .Current.List.Hosts.Select(host => host.Name)
                .Order(StringComparer.Ordinal)
        );
    }

    /// <summary>Another program repaired it, or a newer one wrote it, while the question was open.</summary>
    [Theory]
    [InlineData("""{"version":1,"hosts":[]}""", HostFileState.Usable)]
    [InlineData("""{"version":2}""", HostFileState.Newer)]
    public async Task A_new_list_does_not_replace_a_file_that_is_no_longer_damaged(
        string content,
        HostFileState state
    )
    {
        File.WriteAllText(_hosts.HostsPath, "{");
        var store = _hosts.Started();
        File.WriteAllText(_hosts.HostsPath, content);

        Assert.True(await store.StartNewAsync());

        Assert.Equal(content, File.ReadAllText(_hosts.HostsPath));
        Assert.Equal(state, store.Current.State);
        Assert.Equal([HostStore.FileName], _hosts.Files);
    }

    [Fact]
    public async Task A_file_over_the_limit_is_damaged_and_stays()
    {
        var store = _hosts.Started();
        await using (var file = File.Create(_hosts.HostsPath))
        {
            file.SetLength(HostRules.LongestFile + 1);
        }

        Assert.Equal(HostSave.Unusable, await store.UpdateAsync(list => list.With(_host)));

        Assert.Equal(HostFileState.Damaged, store.Current.State);
        Assert.Equal(HostRules.LongestFile + 1, new FileInfo(_hosts.HostsPath).Length);
        Assert.True(await store.StartNewAsync());
        Assert.Equal(HostFileState.Usable, store.Current.State);
    }

    [Fact]
    public async Task Changes_of_both_programs_stay()
    {
        var (one, other) = (_hosts.Started(), _hosts.Started());

        Assert.Equal(HostSave.Saved, await one.UpdateAsync(list => list.With(_host)));
        Assert.Equal(
            HostSave.Saved,
            await other.UpdateAsync(list => list.With(new SavedHost("b", "B", "b.example")))
        );

        Assert.Equal(["a", "b"], other.Current.List.Hosts.Select(host => host.Id));
        Assert.True(one.Load());
        Assert.Equal(["a", "b"], one.Current.List.Hosts.Select(host => host.Id));
        Assert.False(one.Load());
    }

    [Fact]
    public async Task A_change_that_ends_without_a_list_changes_nothing()
    {
        var store = _hosts.Started();
        await store.UpdateAsync(list => list.With(_host));
        var before = File.ReadAllText(_hosts.HostsPath);

        Assert.Equal(HostSave.Changed, await store.UpdateAsync(_ => HostSave.Changed));

        Assert.Equal(before, File.ReadAllText(_hosts.HostsPath));
        Assert.Equal([_host], store.Current.List.Hosts);
    }

    [Fact]
    public async Task A_lock_that_stays_taken_fails_the_save_and_the_list_stays()
    {
        var store = _hosts.Started(TimeSpan.Zero);
        await store.UpdateAsync(list => list.With(_host));
        await using (_hosts.HoldLock())
        {
            Assert.Equal(HostSave.Failed, await store.UpdateAsync(list => list.Without(_host)));
        }

        Assert.Equal([_host], store.Current.List.Hosts);
        Assert.Equal([_host], _hosts.Started().Current.List.Hosts);
    }

    /// <summary>It could tell a program that can use it again to overwrite a damaged file.</summary>
    [Fact]
    public async Task A_file_damaged_meanwhile_shows_as_damaged()
    {
        var store = _hosts.Started();
        await store.UpdateAsync(list => list.With(_host));
        File.WriteAllText(_hosts.HostsPath, "damaged");

        Assert.Equal(HostSave.Unusable, await store.UpdateAsync(list => list.Without(_host)));
        Assert.Equal(HostFileState.Damaged, store.Current.State);

        File.Delete(_hosts.HostsPath);
        Assert.True(store.Load());
        Assert.Equal(HostFileState.Usable, store.Current.State);
    }

    [Fact]
    public async Task Deleting_a_group_gives_its_settings_to_its_hosts()
    {
        var group = new HostGroup("g", "G") { Settings = new HostSettings("admin", 2222) };
        var store = _hosts.Started();
        await store.UpdateAsync(list =>
            list.With(group)
                .With(_host with { GroupId = "g", Settings = new HostSettings("ann") })
                .With(new SavedHost("b", "B", "b.example"))
        );

        await store.UpdateAsync(list => list.Without(group));

        var list = store.Current.List;
        Assert.Empty(list.Groups);
        Assert.Equal(_host with { Settings = new HostSettings("ann", 2222) }, list.Find("a"));
        Assert.Equal(new HostSettings(), list.Find("b")!.Settings);
    }

    /// <summary>Without the settings of the group the host could connect to another place.</summary>
    [Fact]
    public void A_host_of_a_deleted_damaged_group_does_not_connect()
    {
        var list = _hosts.Read(
            """{"id":"a","name":"A","address":"a","group":"g"}""",
            """{"id":"g","name":"G","settings":{"port":"x"}}"""
        );

        var after = list.Without(list.Groups[0]);

        Assert.Equal(HostFlaws.Group, after.FlawsOf(after.Hosts[0]));
    }

    [Theory]
    [InlineData("Database, main", NameProblem.None)]
    [InlineData("\u05D0\u05D1", NameProblem.None)]
    [InlineData("db.example", NameProblem.None)]
    [InlineData("fe80::1", NameProblem.None)]
    [InlineData("", NameProblem.Blank)]
    [InlineData(" \t", NameProblem.Blank)]
    [InlineData(" db", NameProblem.Hidden)]
    [InlineData("d\u202Eb", NameProblem.Hidden)]
    [InlineData("d\u200Bb", NameProblem.Hidden)]
    [InlineData("d\nb", NameProblem.Hidden)]
    [InlineData("-x", NameProblem.LikeAddress)]
    [InlineData("ann@db", NameProblem.LikeAddress)]
    [InlineData("db:22", NameProblem.LikeAddress)]
    [InlineData("KNOWN", NameProblem.Taken)]
    public void A_name_that_hides_something_or_reads_as_an_address_is_refused(
        string name,
        NameProblem problem
    )
    {
        var list = HostList.Empty.With(new SavedHost("k", "Known", "k"));

        Assert.Equal(problem, list.CheckHostName(name, null));
        Assert.Equal(NameProblem.None, list.CheckHostName("KNOWN", "k"));
        Assert.Equal(NameProblem.TooLong, list.CheckHostName(new string('a', 101), null));
    }

    [Fact]
    public void A_name_that_two_hosts_have_finds_neither()
    {
        var list = HostList.Empty.With(_host).With(new SavedHost("b", "Twice", "b"));
        Assert.Equal("b", list.Named("twice")?.Id);

        list = list.With(new SavedHost("c", "TWICE", "c"));

        Assert.Null(list.Named("Twice"));
        Assert.Equal(_host, list.Named("a"));
    }
}
