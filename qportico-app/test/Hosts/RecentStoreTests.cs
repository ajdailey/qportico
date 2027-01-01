using QPortico.App.Connection;
using QPortico.App.Hosts;

namespace QPortico.App.Tests.Hosts;

public sealed class RecentStoreTests : IDisposable
{
    private static readonly DateTimeOffset _time = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly HostsFixture _hosts = new();

    public void Dispose() => _hosts.Dispose();

    [Fact]
    public async Task The_last_ones_come_first_and_each_once()
    {
        var store = _hosts.Recent();
        for (var i = 0; i < 25; i++)
        {
            Assert.True(await store.UpdateAsync(hosts => hosts.With(Recent($"h{i}", minute: i))));
        }
        await store.UpdateAsync(hosts => hosts.With(Recent("h20", minute: 30)));
        await store.UpdateAsync(hosts => hosts.With(Recent("x", "id", 31)));
        await store.UpdateAsync(hosts => hosts.With(Recent("y", "id", 32)));

        var read = _hosts.Recent().Current;

        Assert.Equal(store.Current, read);
        Assert.Equal(RecentHosts.Most, read.Count);
        Assert.Equal(["y", "h20", "h24", "h23"], read.Take(4).Select(each => each.Typed.Host));
    }

    [Fact]
    public async Task A_user_name_that_can_hold_a_password_is_left_out()
    {
        var store = _hosts.Recent();
        var host = new RecentHost(new Destination("db", "ann:BLOCKTERM", 7), null, _time);

        await store.UpdateAsync(hosts => hosts.With(host));

        Assert.Equal(new Destination("db", null, 7), Assert.Single(_hosts.Recent().Current).Typed);
        Assert.DoesNotContain(
            "BLOCKTERM",
            File.ReadAllText(_hosts.RecentPath),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task The_last_entry_takes_the_file_with_it()
    {
        var store = _hosts.Recent();
        Assert.True(await store.UpdateAsync(_ => []));
        await store.UpdateAsync(hosts => hosts.With(Recent("a")));
        Assert.Equal([RecentStore.FileName], _hosts.Files);

        Assert.True(await store.UpdateAsync(_ => []));

        Assert.Empty(_hosts.Files);
        Assert.Empty(store.Current);
    }

    [Theory]
    [InlineData("damaged", 0)]
    [InlineData("""{"version":1,"hosts":7}""", 0)]
    [InlineData(
        """
        {"version":1,"hosts":[7,{},{"host":"a b","time":"2027-01-01T12:00:00.0000000+00:00"},
          {"host":"a","time":"yesterday"},{"host":"a","port":0,"time":"2027-01-01T12:00:00.0000000+00:00"},
          {"host":"a","user":"u:p","time":"2027-01-01T12:00:00.0000000+00:00"},
          {"host":"good","time":"2027-01-01T12:00:00.0000000+00:00"}]}
        """,
        1
    )]
    public async Task Damage_costs_the_damaged_part(string text, int left)
    {
        File.WriteAllText(_hosts.RecentPath, text);
        var store = _hosts.Recent();
        Assert.Equal(left, store.Current.Count);

        await store.UpdateAsync(hosts => hosts.With(Recent("new")));

        Assert.Equal(left + 1, _hosts.Recent().Current.Count);
    }

    [Fact]
    public async Task A_file_of_a_newer_version_is_not_changed()
    {
        const string text = """{"version":2,"hosts":[]}""";
        File.WriteAllText(_hosts.RecentPath, text);

        Assert.False(await _hosts.Recent().UpdateAsync(hosts => hosts.With(Recent("a"))));

        Assert.Equal(text, File.ReadAllText(_hosts.RecentPath));
    }

    private static RecentHost Recent(string host, string? id = null, int minute = 0) =>
        new(new Destination(host, null), id, _time.AddMinutes(minute));
}
