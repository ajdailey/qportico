using QPortico.App.Hosts;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Hosts;

/// <summary>A <c>hosts.json</c> that another account can write.</summary>
public sealed class HostFileWritersTests : IDisposable
{
    private const string _entry = """{"id":"a","name":"A","address":"a.example"}""";

    private readonly HostsFixture _hosts = new();

    public void Dispose() => _hosts.Dispose();

    [Theory]
    [InlineData(OtherWriters.Some, "Other accounts can write")]
    [InlineData(OtherWriters.ForeignOwner, "Other accounts can write")]
    [InlineData(null, "Cannot tell who can write")]
    public void The_hosts_are_used_and_the_file_says_who_else_can_write_it(
        OtherWriters? writers,
        string logged
    )
    {
        _hosts.Write(_entry);
        _hosts.Os.Writers = writers;

        var store = _hosts.Started();

        Assert.Equal(writers, store.Current.Writers);
        Assert.Equal(writers is null ? "mock rights" : null, store.Current.Doubt);
        Assert.Equal(HostFileState.Usable, store.Current.State);
        Assert.Equal("A", Assert.Single(store.Current.List.Hosts).Name);
        Assert.Contains(logged, _hosts.Log.Text, StringComparison.Ordinal);

        // The same content, and the same rights: nothing new to show or log.
        Assert.False(store.Load());
    }

    [Fact]
    public void Other_rights_alone_count_as_a_change()
    {
        _hosts.Write(_entry);
        var store = _hosts.Started();
        Assert.Equal(OtherWriters.None, store.Current.Writers);

        _hosts.Os.Writers = OtherWriters.Some;
        Assert.True(store.Load());
        Assert.Equal(OtherWriters.Some, store.Current.Writers);

        _hosts.Os.Writers = OtherWriters.None;
        Assert.True(store.Load());
        Assert.Equal(OtherWriters.None, store.Current.Writers);
    }

    /// <summary>A drive without access rights lets others write the new file too.</summary>
    [Theory]
    [InlineData(OtherWriters.Some)]
    [InlineData(OtherWriters.None)]
    [InlineData(null)]
    public async Task A_save_asks_for_the_rights_of_the_new_file(OtherWriters? after)
    {
        _hosts.Write(_entry);
        _hosts.Os.Writers = OtherWriters.Some;
        var store = _hosts.Started();

        var saved = await store.UpdateAsync(list =>
        {
            _hosts.Os.Writers = after;
            return list.With(list.Find("a")! with { Name = "B" });
        });

        Assert.Equal(HostSave.Saved, saved);
        Assert.Equal(after, store.Current.Writers);
    }

    [Fact]
    public void A_finding_stays_when_the_file_becomes_safe_until_the_user_has_checked()
    {
        _hosts.Os.Writers = OtherWriters.Some;
        _hosts.Write(_entry);
        var store = _hosts.Started();
        var finding = store.Current.Finding;
        Assert.NotEqual(0, finding);

        _hosts.Os.Writers = OtherWriters.None;
        Assert.True(store.Load());
        Assert.Equal(finding, store.Current.Finding);

        store.Check(finding);
        Assert.Equal(0, store.Current.Finding);
        Assert.False(store.Load());
        Assert.Equal(0, store.Current.Finding);

        _hosts.Os.Writers = OtherWriters.Some;
        Assert.True(store.Load());
        Assert.NotEqual(0, store.Current.Finding);
        Assert.NotEqual(finding, store.Current.Finding);
    }

    [Theory]
    [InlineData(OtherWriters.Some)]
    [InlineData(null)]
    public void A_checked_file_that_others_can_still_write_is_found_again_once_it_changes(
        OtherWriters? writers
    )
    {
        _hosts.Os.Writers = writers;
        _hosts.Write(_entry);
        var store = _hosts.Started();
        store.Check(store.Current.Finding);
        Assert.False(store.Load());
        Assert.Equal(0, store.Current.Finding);

        _hosts.Write(_entry.Replace("a.example", "b.example", StringComparison.Ordinal));
        Assert.True(store.Load());

        Assert.NotEqual(0, store.Current.Finding);
    }

    [Fact]
    public void A_newer_finding_stays_when_the_user_has_checked_the_one_before()
    {
        _hosts.Os.Writers = OtherWriters.Some;
        _hosts.Write(_entry);
        var store = _hosts.Started();
        var seen = store.Current.Finding;
        _hosts.Os.Writers = OtherWriters.ForeignOwner;
        store.Load();

        store.Check(seen);

        Assert.NotEqual(0, store.Current.Finding);
    }

    /// <summary>The save is the first to read what another account wrote, and then makes the file safe.</summary>
    [Fact]
    public async Task A_save_keeps_what_it_finds_before_it_writes()
    {
        _hosts.Write(_entry);
        var store = _hosts.Started();
        Assert.Equal(0, store.Current.Finding);
        _hosts.Os.Writers = OtherWriters.Some;

        await store.UpdateAsync(list =>
        {
            _hosts.Os.Writers = OtherWriters.None;
            return list.With(list.Find("a")! with { Name = "B" });
        });

        Assert.Equal(OtherWriters.None, store.Current.Writers);
        Assert.NotEqual(0, store.Current.Finding);
        Assert.Contains("Other accounts can write", _hosts.Log.Text, StringComparison.Ordinal);
    }

    /// <summary>A drive without access rights: the user's own change is nothing new to check.</summary>
    [Fact]
    public async Task An_own_save_is_no_finding()
    {
        _hosts.Os.Writers = OtherWriters.Some;
        _hosts.Write(_entry);
        var store = _hosts.Started();
        store.Check(store.Current.Finding);

        await store.UpdateAsync(list => list.With(list.Find("a")! with { Name = "B" }));

        Assert.Equal(OtherWriters.Some, store.Current.Writers);
        Assert.Equal(0, store.Current.Finding);
    }

    [Fact]
    public void A_damaged_file_keeps_the_finding_for_when_it_is_repaired()
    {
        _hosts.Os.Writers = OtherWriters.Some;
        File.WriteAllText(_hosts.HostsPath, "{");
        var store = _hosts.Started();
        Assert.Equal(HostFileState.Damaged, store.Current.State);

        _hosts.Os.Writers = OtherWriters.None;
        _hosts.Write(_entry);
        store.Load();

        Assert.Equal(HostFileState.Usable, store.Current.State);
        Assert.NotEqual(0, store.Current.Finding);
    }

    /// <summary>With the real rights of a file.</summary>
    [Fact]
    public async Task On_Unix_a_save_makes_the_file_the_accounts_own()
    {
        UnixMode.SkipUnlessKept(_hosts.Folder);
        _hosts.Write(_entry);
        UnixMode.Set(
            _hosts.HostsPath,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherWrite
        );
        var store = new HostStore(
            _hosts.Folder,
            OsTraits.Current,
            _hosts.Log,
            new QPortico.Core.Logging.SecretNames()
        );
        store.Load();
        Assert.Equal(OtherWriters.Some, store.Current.Writers);

        await store.UpdateAsync(list => list.With(list.Find("a")! with { Name = "B" }));

        Assert.Equal(OtherWriters.None, store.Current.Writers);
    }
}
