using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.Tests.Connection;
using QPortico.App.View;
using QPortico.Core.Logging;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>The edit window over a real file, which another program can change too.</summary>
public sealed class HostEditControllerTests : IDisposable
{
    private static readonly HostGroup _databases = new("aaaaaaaaaaaaaaaa", "Databases")
    {
        Settings = new HostSettings("admin", null),
    };
    private static readonly SavedHost _main = new("1111111111111111", "Main", "db.example")
    {
        GroupId = _databases.Id,
        Settings = new HostSettings(null, 2222),
    };
    private static readonly SavedHost _gate = new("2222222222222222", "Gate", "gate.example");

    private readonly FakeMainView _view = new();
    private readonly Services _services = new();

    private FakeHostsView Panel => _view.HostsPanel;

    private FakeHostEditView Window => Panel.Window!;

    private HostList List => _services.App.Hosts.Current.List;

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    [Fact]
    public async Task The_window_shows_a_host_and_saves_it()
    {
        await Edit("Main");
        Assert.Equal("Edit Host: Main", Window.Options.Title);
        Assert.Equal(
            new HostEditForm("Main", "db.example", "", "2222") { GroupId = _databases.Id },
            Window.Form
        );
        Assert.Equal(["No group", "Databases"], Window.Options.Groups!.Select(each => each.Name));

        Window.Submit(
            new HostEditForm(" Other ", " new.example ", " ann ", "") { IsFavorite = true }
        );
        Assert.True(Window.IsSaving);
        _services.Ui.RunUntil(() => Window.IsClosed);

        Assert.Equal(
            new SavedHost(_main.Id, "Other", "new.example")
            {
                IsFavorite = true,
                Settings = new HostSettings("ann", null),
            },
            List.Find(_main.Id)
        );
        Assert.Equal($":none:{_main.Id}", Panel.SelectedKey);
    }

    [Theory]
    [InlineData("", "a", "", "", UiText.HostNameBlank, HostFlaws.Name)]
    [InlineData("ann@db", "a", "", "", UiText.HostNameLikeAddress, HostFlaws.Name)]
    [InlineData("gATE", "a", "", "", UiText.HostNameTaken, HostFlaws.Name)]
    [InlineData("A\u202eb", "a", "", "", UiText.HostNameHidden, HostFlaws.Name)]
    [InlineData("A", "ann@a", "", "", UiText.HostAddressBad, HostFlaws.Address)]
    [InlineData("A", "", "", "", UiText.HostAddressBad, HostFlaws.Address)]
    [InlineData("A", "a", "ann:flagword", "", UiText.HostUserColon, HostFlaws.User)]
    [InlineData("A", "a", "a\nb", "", UiText.HostUserBad, HostFlaws.User)]
    [InlineData("A", "a", "", "0", UiText.ConnectBadPort, HostFlaws.Port)]
    [InlineData("A", "a", "", "65536", UiText.ConnectBadPort, HostFlaws.Port)]
    public async Task A_field_that_cannot_be_saved_is_named(
        string name,
        string address,
        string user,
        string port,
        UiText reason,
        HostFlaws field
    )
    {
        await Edit("Main");

        Window.Submit(new HostEditForm(name, address, user, port));

        Assert.Equal(Messages.Get(reason), Window.Error);
        Assert.Equal(field, Window.Marked);
        Assert.False(Window.IsSaving);
        Assert.Equal([_main, _gate], List.Hosts);
    }

    /// <summary>The question comes before the change of the other program is lost.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_change_of_another_program_is_replaced_only_after_a_question(bool isDeleted)
    {
        await Edit("Gate");
        await Other(list =>
            isDeleted ? list.Without(_gate) : list.With(_gate with { Address = "theirs.example" })
        );

        Window.Submit(new HostEditForm("Mine", "mine.example", "", ""));
        _services.Ui.RunUntil(() => Panel.Question is not null);

        Assert.Equal(Messages.Get(UiText.HostSaveChanged), Window.Error);
        Assert.Contains("Mine", Panel.Question!.Value.Text.Text, StringComparison.Ordinal);
        Assert.Equal(isDeleted ? null : "theirs.example", List.Find(_gate.Id)?.Address);
        Panel.Question.Value.Accept();
        _services.Ui.RunUntil(() => Window.IsClosed);
        Assert.Equal("mine.example", List.Find(_gate.Id)!.Address);
    }

    [Fact]
    public async Task A_change_of_another_host_stays_without_a_question()
    {
        await Edit("Gate");
        await Other(list => list.With(_main with { Address = "theirs.example" }));

        Window.Submit(new HostEditForm("Gate", "mine.example", "", ""));
        _services.Ui.RunUntil(() => Window.IsClosed);

        Assert.Null(Panel.Question);
        Assert.Equal(["theirs.example", "mine.example"], List.Hosts.Select(host => host.Address));
    }

    [Fact]
    public async Task A_name_or_group_that_another_program_took_keeps_the_window_open()
    {
        await Edit("Gate");
        await Other(list =>
            list.With(new SavedHost("3333333333333333", "New", "new.example")).Without(_databases)
        );

        Window.Submit(new HostEditForm("new", "gate.example", "", ""));
        _services.Ui.RunUntil(() => Window.Error is not null);
        Assert.Equal(HostFlaws.Name, Window.Marked);

        Window.Submit(new HostEditForm("Gate", "gate.example", "", "") { GroupId = _databases.Id });
        _services.Ui.RunUntil(() => Window.Marked == HostFlaws.Group);
        Assert.Equal(Messages.Get(UiText.HostSaveGroupGone), Window.Error);
        Assert.False(Window.IsClosed);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_window_open()
    {
        await Edit("Gate");
        Directory.Delete(_services.Settings, recursive: true);
        File.WriteAllText(_services.Settings, "");

        Window.Submit(new HostEditForm("Gate", "gate.example", "", ""));
        _services.Ui.RunUntil(() => Window.Error is not null);

        Assert.Equal(Messages.Get(UiText.HostSaveFailed), Window.Error);
        Assert.False(Window.IsSaving || Window.IsClosed);
        File.Delete(_services.Settings);
    }

    [Fact]
    public async Task A_new_group_takes_the_host_it_was_made_for()
    {
        await Start();

        Panel.Choose("Gate", HostAction.NewGroup);
        Assert.Null(Window.Options.Groups);
        Window.Submit(new HostEditForm("Gates", "", "ops", ""));
        _services.Ui.RunUntil(() => Window.IsClosed);

        var group = List.Groups.Single(each => each.Name == "Gates");
        Assert.Equal(new HostSettings("ops", null), group.Settings);
        Assert.Equal(group.Id, List.Find(_gate.Id)!.GroupId);
        Assert.Equal("ops@gate.example", Panel.Item("Gate").Detail);
    }

    [Fact]
    public async Task A_duplicate_has_a_free_name_and_an_id_of_its_own()
    {
        await Start();

        Panel.Choose("Main", HostAction.Duplicate);
        Assert.Equal("Main 2", Window.Form.Name);
        Window.Submit(Window.Form);
        _services.Ui.RunUntil(() => Window.IsClosed);

        var copy = List.Hosts[^1];
        Assert.NotEqual(_main.Id, copy.Id);
        Assert.Equal(_main with { Id = copy.Id, Name = "Main 2" }, copy);
    }

    [Fact]
    public async Task The_lines_say_where_each_value_comes_from()
    {
        _services.Config.User("Host db.example", "  User file", "  Port 2200", "  Hostname real");
        await Edit("Main");
        Assert.Equal(Messages.Get(UiText.HostSourceReading), Window.Sources!.User);

        _services.Ui.RunUntil(() => Window.Sources!.User.StartsWith("Empty", Ordinal));
        Assert.Equal(
            new HostSourceTexts(
                "The SSH configuration connects to real",
                "Empty: admin, from the group Databases",
                "Replaces 2200, from ~/.ssh/config, line 3"
            ),
            Window.Sources
        );

        Window.Change(new HostEditForm("Main", "db.example", "me2", ""));
        _services.Ui.RunUntil(() => Window.Sources!.Port.StartsWith("Empty", Ordinal));
        Assert.Equal("Replaces file, from ~/.ssh/config, line 2", Window.Sources!.User);
        Assert.Equal("Empty: 2200, from ~/.ssh/config, line 3", Window.Sources.Port);

        Window.Change(new HostEditForm("Main", "lone.example", "", ""));
        _services.Ui.RunUntil(() => Window.Sources!.Port.StartsWith("Empty: 22,", Ordinal));
        Assert.Equal(
            new HostSourceTexts("", "Empty: me, the default", "Empty: 22, the default"),
            Window.Sources
        );

        Window.Change(new HostEditForm("Main", "", "", ""));
        Assert.Equal(new HostSourceTexts("", "", ""), Window.Sources);
    }

    /// <summary>The file is the user's own business; the host can be saved all the same.</summary>
    [Fact]
    public async Task A_configuration_file_that_cannot_be_used_shows_below_the_fields()
    {
        _services.Config.User("Include");
        await Edit("Gate");

        _services.Ui.RunUntil(() => Window.Sources!.User.Contains("line 1", Ordinal));

        Window.Submit(new HostEditForm("Gate", "gate.example", "ann", ""));
        _services.Ui.RunUntil(() => Window.IsClosed);
    }

    /// <summary>A line of the window that differs from the connection would mislead the user.</summary>
    [Fact]
    public async Task The_window_and_the_connection_have_the_same_values()
    {
        const int seed = 1;
        var random = new SeededRandom(seed);
        string?[] users = [null, "ann", "ops"];
        int?[] ports = [null, 22, 2222];
        await Start();
        for (var round = 0; round < 60; round++)
        {
            var group = _databases with { Settings = Settings() };
            var host = _gate with
            {
                GroupId = random.Next(3) == 0 ? null : group.Id,
                Settings = Settings(),
            };
            _services.Config.User([
                "Host gate.example",
                .. users[random.Next(3)] is { } user ? [$"User {user}1"] : Array.Empty<string>(),
                .. ports[random.Next(3)] is { } port ? [$"Port {port}"] : Array.Empty<string>(),
            ]);
            await Other(_ => new HostList([group], [host]));
            _services.App.Hosts.Load();
            var plan = await new TargetBuilder(
                _services.App.Sessions,
                _services.App.Os,
                new TextLog(),
                new UserNameMask(new SecretNames())
            ).BuildAsync(
                HostRequest.Of(SavedTarget.Find(List, host.Id)!),
                TestContext.Current.CancellationToken
            );

            // Without the host's own values the window shows those below it.
            var (shownUser, shownPort) = await Shown(host with { Settings = new() });

            var target = plan.Target;
            Assert.True(
                (host.Settings.User ?? shownUser) == target.User
                    && (host.Settings.Port?.ToString(Invariant) ?? shownPort)
                        == target.Port.ToString(Invariant),
                $"seed {seed}, round {round}: {shownUser} {shownPort}, {target.User} {target.Port}"
            );
        }

        HostSettings Settings() => new(users[random.Next(3)], ports[random.Next(3)]);
    }

    private static StringComparison Ordinal => StringComparison.Ordinal;

    private static System.Globalization.CultureInfo Invariant =>
        System.Globalization.CultureInfo.InvariantCulture;

    /// <summary>Returns the values that the lines below empty fields name.</summary>
    private async Task<(string User, string Port)> Shown(SavedHost host)
    {
        var window = new FakeHostEditView(
            new HostEditForm(host.Name, host.Address, "", ""),
            new HostEditOptions("")
        );
        var sources = new HostSources(_services.App, new HurriedClock());
        sources.Find(window.Form, List.FindGroup(host.GroupId), window);
        await Task.Run(() =>
            _services.Ui.RunUntil(() => window.Sources!.User.StartsWith("Empty", Ordinal))
        );
        return (Value(window.Sources!.User), Value(window.Sources.Port));

        static string Value(string line) => line["Empty: ".Length..line.IndexOf(',', Ordinal)];
    }

    /// <summary>Waits out no pause.</summary>
    private sealed class HurriedClock : TimeProvider
    {
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        ) => System.CreateTimer(callback, state, TimeSpan.Zero, period);
    }

    private async Task Start()
    {
        await _services.App.Hosts.UpdateAsync(_ => new HostList([_databases], [_main, _gate]));
        _ = new MainController(_view, _services.App);
    }

    private async Task Edit(string name)
    {
        await Start();
        Panel.Choose(name, HostAction.Edit);
    }

    /// <summary>Changes the file as another program does.</summary>
    private async Task Other(Func<HostList, HostChange> change)
    {
        var store = new HostStore(
            _services.Settings,
            OsTraits.Current,
            new TextLog(),
            new SecretNames()
        );
        Assert.Equal(HostSave.Saved, await store.UpdateAsync(change));
    }
}
