using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.View;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user chooses on a row of the panel or in its menu.</summary>
public sealed class HostChoicesTests : HostsScene
{
    [Fact]
    public async Task A_host_connects_with_its_settings_and_counts_its_sessions()
    {
        await Start();

        Panel.Choose("Main", HostAction.Connect);
        var target = await Connect();

        Assert.Equal(("db.example", "admin", 2222), (target.Host, target.User, target.Port));
        Until(() => Panel.Item("Main").Sessions == 1);
        Assert.Equal(
            "Main, admin@db.example:2222, connected, 1 session, group Databases",
            Panel.Item("Main").Spoken
        );
        Assert.Equal("Main", View.Sessions[0].Title);
    }

    [Fact]
    public async Task Going_to_a_session_selects_the_next_one_of_the_host()
    {
        await Start();
        foreach (var name in new[] { "Main", "Gate", "Main" })
        {
            Panel.Choose(name, HostAction.Connect);
            await Connect();
        }
        Until(() => Panel.Item("Main").Sessions == 2 && Panel.Item("Gate").Sessions == 1);

        Panel.Choose("Main", HostAction.GoToSession);
        Assert.Same(View.Sessions[0], View.SelectedSession);
        Panel.Choose("Main", HostAction.GoToSession);
        Assert.Same(View.Sessions[2], View.SelectedSession);
        Panel.Choose("Gate", HostAction.GoToSession);
        Assert.Same(View.Sessions[1], View.SelectedSession);
    }

    [Fact]
    public async Task A_deleted_host_leaves_the_recent_ones_and_its_session()
    {
        await Start();
        Panel.Choose("Gate", HostAction.Connect);
        await Connect();
        Until(() => Panel.Names.Contains("Recent"));

        Panel.Choose("Gate", HostAction.Delete);
        Assert.Contains("Gate", Panel.Question!.Value.Text.Text, StringComparison.Ordinal);
        Assert.Contains("Gate", Panel.Names);
        Panel.Question.Value.Accept();
        Until(() => !Panel.Names.Contains("Recent") && !Panel.Names.Contains("Gate"));

        Assert.Single(View.Sessions);
        Assert.Equal([Main], List.Hosts);
    }

    [Fact]
    public async Task A_deleted_group_gives_its_hosts_its_settings()
    {
        await Start();

        Panel.Choose("Databases", HostAction.Delete);
        Panel.Question!.Value.Accept();
        Until(() => !Panel.Names.Contains("Databases"));

        Assert.Equal("admin@db.example:2222", Panel.Item("Main").Detail);
        Assert.Equal(new HostSettings("admin", 2222), List.Find(Main.Id)!.Settings);
    }

    [Fact]
    public async Task The_menu_makes_a_favorite_moves_and_copies()
    {
        await Start();

        Assert.False(Panel.Entry("Gate", HostAction.Favorite).IsChecked);
        Panel.Choose("Gate", HostAction.Favorite);
        Until(() => Panel.Names.First() == "Favorites");
        Assert.True(Panel.Entry("Gate", HostAction.Favorite).IsChecked);

        Panel.Choose("Gate", HostAction.Move, Databases.Id);
        Until(() => List.Find(Gate.Id)!.GroupId == Databases.Id);
        Assert.DoesNotContain("No group", Panel.Names);
        var groups = Panel.Entry("Gate", HostAction.Move).Entries;
        Assert.Equal(
            [(null, false), ("Databases", true)],
            groups
                .Where(entry => entry?.Action == HostAction.Move)
                .Select(entry => (entry!.GroupName, entry.IsChecked == true))
        );

        Panel.Choose("Gate", HostAction.CopyAddress);
        Assert.Equal("gate.example", View.Copied);
    }

    [Fact]
    public void A_damaged_host_opens_its_window_in_place_of_a_session()
    {
        Directory.CreateDirectory(Services.Settings);
        File.WriteAllText(
            HostsPath,
            """
            {"version":1,"hosts":[
              {"id":"1111111111111111","kind":"ssh","name":"Bad","address":"a b"},
              {"id":"2222222222222222","kind":"rocket","name":"Later","address":"x"}]}
            """
        );
        Services.App.Hosts.Load();
        Create();

        Panel.Choose("Bad", HostAction.Connect);
        Assert.Equal(HostFlaws.Address, Panel.Window!.Marked);
        Assert.NotNull(Panel.Window.Error);
        Panel.Choose("Later", HostAction.Connect);

        Assert.Equal("Needs a newer version of QPortico", View.Notice);
        Assert.Empty(View.Sessions);
        Assert.False(Panel.Entry("Bad", HostAction.Connect).IsEnabled);
        Assert.False(Panel.Entry("Later", HostAction.Edit).IsEnabled);
    }

    [Fact]
    public async Task A_recent_host_can_be_saved_and_a_name_of_the_file_copied()
    {
        Services.Config.User("Host build");
        var controller = Create();
        Panel.Activate();
        Until(() => Panel.Names.Contains("build"));
        controller.Open(new Destination("river.example", "ann", 2200));
        await Connect();
        Until(() => Panel.Names.Contains("ann@river.example:2200"));

        Panel.Choose("ann@river.example:2200", HostAction.Save);
        Assert.Equal(
            new HostEditForm("river.example", "river.example", "ann", "2200"),
            Panel.Window!.Form
        );
        Panel.Choose("build", HostAction.Save);
        Assert.Equal(new HostEditForm("build", "build", "", ""), Panel.Window!.Form);
    }
}
