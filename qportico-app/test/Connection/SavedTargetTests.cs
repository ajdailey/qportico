using QPortico.App.Connection;
using QPortico.App.Hosts;

namespace QPortico.App.Tests.Connection;

/// <summary>What a connection takes from a saved host.</summary>
public sealed class SavedTargetTests : IDisposable
{
    private static readonly HostGroup _group = new("g", "Group")
    {
        Settings = new HostSettings("groupuser", 7001),
    };

    private static readonly SavedHost _host = new("h", "Database, main", "db")
    {
        GroupId = "g",
        Settings = new HostSettings("hostuser"),
    };

    private readonly BuilderFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public async Task The_host_and_its_group_go_before_the_configuration_file()
    {
        var plan = await _fixture.Plan(
            Request(),
            "Match user hostuser",
            "Hostname db.internal.example",
            "User configuser",
            "Port 9",
            "ProxyJump gate"
        );

        Assert.Equal("db.internal.example", plan.Target.Host);
        Assert.Equal("hostuser", plan.Target.User);
        Assert.Equal(7001, plan.Target.Port);
        // What the host and the group state is not for the jump host.
        var jump = BuilderFixture.Route(plan.Target).Last();
        Assert.Equal(("gate", "local", 22), (jump.Host, jump.User, jump.Port));
    }

    [Fact]
    public async Task What_was_typed_goes_before_the_host()
    {
        var plan = await _fixture.Plan(
            Request() with
            {
                Typed = new Destination("db", "typed", 22),
            }
        );

        Assert.Equal(("typed", 22), (plan.Target.User, plan.Target.Port));
    }

    [Theory]
    [InlineData(HostFlaws.Port)]
    [InlineData(HostFlaws.Group)]
    [InlineData(HostFlaws.Kind)]
    public async Task A_damaged_host_does_not_connect(HostFlaws flaws)
    {
        var request = new HostRequest(
            new Destination("db", null),
            new SavedTarget(_host, _group, flaws)
        );

        var failure = await Assert.ThrowsAsync<PlanException>(() => _fixture.Plan(request));

        Assert.Equal((PlanProblem.SavedHost, flaws), (failure.Problem, failure.Flaws));
        Assert.Empty(_fixture.Files.Read);
    }

    [Fact]
    public void A_request_takes_the_host_as_it_is_now_and_keeps_a_deleted_one()
    {
        var now = Target(_host with { Address = "new.example" });

        var refreshed = Request().Refresh(id => id == "h" ? now : null);

        Assert.Equal(new HostRequest(new Destination("new.example", null), now), refreshed);
        Assert.Equal(refreshed, refreshed.Refresh(_ => null));
    }

    /// <summary>Only these make the line that the changes apply to the next connection.</summary>
    [Fact]
    public void A_name_changes_no_connection_and_a_setting_does()
    {
        var before = Target(_host);

        Assert.True(before.IsSameTarget(Target(_host with { Name = "New", IsFavorite = true })));
        Assert.False(before.IsSameTarget(Target(_host with { Address = "other" })));
        Assert.False(before.IsSameTarget(Target(_host with { GroupId = null })));
        Assert.False(
            before.IsSameTarget(Target(_host with { Settings = new HostSettings("hostuser", 1) }))
        );
    }

    private static SavedTarget Target(SavedHost host) =>
        SavedTarget.Find(HostList.Empty.With(_group).With(host), host.Id)!;

    private static HostRequest Request() => HostRequest.Of(Target(_host));
}
