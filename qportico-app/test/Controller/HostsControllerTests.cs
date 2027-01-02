using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Connection;
using QPortico.App.Hosts;
using QPortico.App.View;

namespace QPortico.App.Tests.Controller;

/// <summary>What the panel with the hosts shows, and when it reads the files again.</summary>
public sealed class HostsControllerTests : HostsScene
{
    [Fact]
    public async Task The_panel_shows_the_list_at_once_and_the_other_files_later()
    {
        Services.Config.User("Host build", "  User ann");
        await Start();

        Assert.True(Panel.IsShown);
        Assert.Equal(HostPanelSettings.UsualWidth, Panel.Width);
        Assert.Equal(["Databases", "Main", "No group", "Gate"], Panel.Names);
        Assert.Equal("admin@db.example:2222", Panel.Item("Main").Detail);

        Panel.Activate();
        Until(() => Panel.Names.Contains("build"));

        Assert.Equal("", Panel.Item("build").Detail);
        Panel.SelectRow("build");
        Until(() => Panel.Item("build").Detail == "ann@build");
        Assert.Equal("build, ann@build, group From ~/.ssh/config", Panel.Item("build").Spoken);
    }

    [Fact]
    public async Task A_file_without_a_change_fills_nothing_again()
    {
        await Start();
        Panel.Activate();
        Services.Ui.RunNext();
        var fills = Panel.Fills;

        Panel.Activate();
        Services.Ui.RunNext();

        Assert.Equal(fills, Panel.Fills);
    }

    [Fact]
    public async Task A_change_of_another_program_shows_when_the_window_is_active_again()
    {
        await Start();
        var other = new HostStore(
            Services.Settings,
            Core.Util.Os.OsTraits.Current,
            new Connection.TextLog(),
            new Core.Logging.SecretNames()
        );
        await other.UpdateAsync(list => list.Without(Gate));

        Panel.Activate();
        Until(() => !Panel.Names.Contains("Gate"));

        Assert.Equal(["Databases", "Main"], Panel.Names);
    }

    [Fact]
    public async Task A_login_makes_a_recent_host_and_an_attempt_does_not()
    {
        Services.App.Hosts.Load();
        var controller = Create();
        Services.Ssh.Login = (_, _) => throw new IOException("mock");
        controller.Open(new Destination("other.example", null));
        Until(() => View.Enabled[CommandId.ConnectAgain]);
        Services.Ssh.Login = (_, _) => Task.CompletedTask;
        controller.Open(new Destination("river.example", "ann", 2200));
        await Connect();
        Until(() => Panel.Names.Contains("ann@river.example:2200"));

        Assert.DoesNotContain("other.example", Panel.Names);
        Assert.Contains(
            "\"river.example\"",
            File.ReadAllText(RecentPath),
            StringComparison.Ordinal
        );

        Panel.Choose("Recent", HostAction.ClearRecent);
        Until(() => !Panel.Names.Contains("Recent"));
        Assert.False(File.Exists(RecentPath));
    }

    [Fact]
    public async Task Without_the_preference_no_recent_host_is_kept()
    {
        var controller = Create();
        controller.Open(new Destination("river.example", null));
        await Connect();
        Until(() => Panel.Names.Contains("Recent"));
        View.Choose(CommandId.Preferences);
        var (shown, submit) = View.Preferences!.Value;
        Assert.True(shown.RecentHosts);

        Assert.Null(submit(shown with { RecentHosts = false }));
        Until(() => !File.Exists(RecentPath));
        controller.Open(new Destination("lake.example", null));
        await Connect();
        Until(() => View.Protection.Text is not null);

        Assert.Empty(Panel.Names);
        await Services.App.Workers.CloseAsync(TestSettings.Bound);
        Assert.False(File.Exists(RecentPath));
    }

    [Fact]
    public async Task A_group_closes_and_opens_and_both_are_saved()
    {
        await Start();

        Panel.Toggle("Databases", isOpen: false);
        Assert.Equal(["Databases", "No group", "Gate"], Panel.Names);
        Assert.Equal("Databases, 1, closed", Panel.Item("Databases").Spoken);
        Panel.Search("main");
        Assert.Equal(["Databases", "Main"], Panel.Names);
        Panel.Search("");
        Panel.Resize(300);

        Assert.Equal(["Databases", "No group", "Gate"], Panel.Names);
        await Wait.Until(() =>
            Services.App.Settings.Current.Hosts is { Width: 300, Closed.Text: { } closed }
            && closed == Databases.Id
        );
        Panel.Toggle("Databases", isOpen: true);
        await Wait.Until(() => Services.App.Settings.Current.Hosts.Closed.Text is null);
    }

    [Fact]
    public async Task The_commands_show_and_hide_the_panel()
    {
        await Start();
        Assert.True(View.Marks[CommandId.HostsPanel]);

        View.Choose(CommandId.HostsPanel);
        Assert.False(Panel.IsShown);
        Assert.False(View.Marks[CommandId.HostsPanel]);
        await Wait.Until(() => !Services.App.Settings.Current.Hosts.IsShown);

        View.Choose(CommandId.OpenSavedHost);
        Assert.True(Panel.IsShown);
        Assert.Equal(1, Panel.SearchFocuses);
        View.Choose(CommandId.OpenSavedHost);
        Assert.True(Panel.IsShown);
        Assert.Equal(2, Panel.SearchFocuses);
        await Wait.Until(() => Services.App.Settings.Current.Hosts.IsShown);
    }

    [Fact]
    public void An_empty_list_and_a_search_without_a_hit_say_so()
    {
        Create();
        Assert.Equal("Your saved hosts show here.", Panel.Content.Note);
        Assert.Equal([HostAction.NewHost], Panel.Content.Actions);

        Panel.Choose(null, HostAction.NewHost);
        Panel.Window!.Submit(new HostEditForm("Gate", "gate.example", "", ""));
        Until(() => Panel.Window.IsClosed);

        Assert.Null(Panel.Content.Note);
        Panel.Search("nowhere");
        Assert.Equal("No host has these words.", Panel.Content.Note);
        Assert.Empty(Panel.Content.Items);
    }

    [Fact]
    public void A_damaged_file_stays_until_the_user_starts_a_new_one()
    {
        Directory.CreateDirectory(Services.Settings);
        File.WriteAllText(HostsPath, "{");
        Services.App.Hosts.Load();
        Create();
        Assert.Equal([HostAction.TryAgain, HostAction.StartNew], Panel.Content.Actions);
        Assert.Contains(HostsPath, Panel.Content.Note!, StringComparison.Ordinal);

        Panel.Choose(null, HostAction.NewHost);
        Panel.Window!.Submit(new HostEditForm("Gate", "gate.example", "", ""));
        Until(() => Panel.Window.Error is not null);
        Assert.False(Panel.Window.IsClosed);
        Assert.False(Panel.Window.IsSaving);
        Assert.Equal("{", File.ReadAllText(HostsPath));

        Panel.Choose(null, HostAction.StartNew);
        Panel.Question!.Value.Accept();
        Until(() => Panel.Content.Actions is [HostAction.NewHost]);
        Assert.Single(Directory.GetFiles(Services.Settings, "hosts.json.*.invalid"));
    }

    [Fact]
    public void A_repaired_file_shows_after_try_again()
    {
        Directory.CreateDirectory(Services.Settings);
        File.WriteAllText(HostsPath, "{");
        Services.App.Hosts.Load();
        Create();
        File.WriteAllText(HostsPath, HostsJson.Write(new HostList([], [Gate])));

        Panel.Choose(null, HostAction.TryAgain);
        Until(() => Panel.Names.Contains("Gate"));

        Assert.Null(Panel.Content.Note);
    }

    [Fact]
    public async Task A_damaged_configuration_file_is_a_row_with_its_place()
    {
        Services.Config.User("", "Include");
        await Start();
        Panel.Activate();

        Until(() => Panel.Names.Contains("From ~/.ssh/config"));

        var row = Panel.Content.Items[^1];
        Assert.Equal(HostItemKind.Message, row.Kind);
        Assert.Contains("~/.ssh/config, line 2", row.Name, StringComparison.Ordinal);
    }
}
