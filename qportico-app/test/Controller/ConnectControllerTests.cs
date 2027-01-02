using QPortico.App.Command;
using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>Saving a host from the Connect dialog and from a session, and a name in place of an address.</summary>
public sealed class ConnectControllerTests : IDisposable
{
    private static readonly HostGroup _web = new("aaaaaaaaaaaaaaaa", "Web");
    private static readonly SavedHost _gate = new("2222222222222222", "Gate, old", "gate.example")
    {
        Settings = new HostSettings("admin", 2222),
    };

    private readonly FakeMainView _view = new();
    private readonly Services _services = new();

    private HostList List => _services.App.Hosts.Current.List;

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    [Fact]
    public async Task A_host_is_saved_as_typed_and_then_opens()
    {
        _services.Config.User("Host river", "  Port 2200");
        await Start();
        Submit(new("ann@river", "", "") { Save = new(" River ", _web.Id) });
        Assert.Empty(_view.Answers);
        Assert.Empty(_view.Sessions);

        Until(() => _view.Answers.Count == 1);
        Assert.Null(_view.Answers[0]);
        var target = await Connect();

        var saved = List.Named("river")!;
        Assert.Equal(("River", "river", _web.Id), (saved.Name, saved.Address, saved.GroupId));
        // The port of the file is not copied, so a later change of the file counts.
        Assert.Equal(new HostSettings("ann", null), saved.Settings);
        Assert.Equal(("river", "ann", 2200), (target.Host, target.User, target.Port));
        Assert.Equal("River", _view.Sessions[0].Title);
        Until(() => _view.HostsPanel.Names.Contains("River"));
    }

    [Theory]
    [InlineData("river", "", UiText.HostNameBlank)]
    [InlineData("river", "gate, OLD", UiText.HostNameTaken)]
    [InlineData("river", "db:22", UiText.HostNameLikeAddress)]
    [InlineData("river", "me:flagword@river", UiText.HostNameLikeLogin)]
    [InlineData("me:flagword@river", "River", UiText.HostUserColon)]
    [InlineData("gate, old", "River", UiText.ConnectIsSaved)]
    public async Task What_cannot_be_saved_keeps_the_dialog_and_opens_nothing(
        string host,
        string name,
        UiText error
    )
    {
        await Start();

        Submit(new(host, "", "") { Save = new(name, null) });

        Assert.Equal([Messages.Get(error)], _view.Answers);
        Assert.Empty(_view.Sessions);
        Assert.Equal([_gate], List.Hosts);
        Assert.DoesNotContain("flagword", string.Concat(_services.App.Recent.Snapshot()));
    }

    /// <summary>The list of this program is older than the file.</summary>
    [Fact]
    public async Task A_name_that_another_program_took_keeps_the_dialog()
    {
        await Start();
        var other = new HostStore(
            _services.Settings,
            Core.Util.Os.OsTraits.Current,
            new Connection.TextLog(),
            new Core.Logging.SecretNames()
        );
        await other.UpdateAsync(list =>
            list.With(new SavedHost(HostList.NewId(), "River", "other.example"))
        );

        Submit(new("river", "", "") { Save = new("River", null) });
        Until(() => _view.Answers.Count == 1);

        Assert.Equal(Messages.Get(HostTexts.Problem(HostSave.NameTaken)), _view.Answers[0]);
        Assert.Empty(_view.Sessions);
        Assert.Equal("other.example", List.Named("River")!.Address);
    }

    [Fact]
    public async Task A_name_alone_is_the_saved_host_and_typed_fields_go_before_it()
    {
        await Start();

        Assert.Null(Submit(new("GATE, old", "ann", "")));
        var target = await Connect();

        Assert.Equal(("gate.example", "ann", 2222), (target.Host, target.User, target.Port));
        Assert.Equal("Gate, old", _view.Sessions[0].Title);
    }

    [Fact]
    public void A_text_with_a_user_or_port_is_never_a_name()
    {
        var list = new HostList([], [new("1111111111111111", "river", "db.example")]);

        Assert.Equal("db.example", ConnectController.Find(list, "river")!.Typed.Host);
        Assert.Null(ConnectController.Find(list, "ann@river")!.Saved);
        Assert.Null(ConnectController.Find(list, "river:22")!.Saved);
        Assert.Null(ConnectController.Find(list, "no such host"));
        Assert.False(MainController.CanOpen(list, "no such host"));
    }

    [Fact]
    public async Task The_command_line_opens_a_saved_host()
    {
        (await Start()).OpenNamed("gate, old");

        Assert.Equal("admin", (await Connect()).User);
    }

    [Fact]
    public async Task A_session_is_saved_and_connects_again_as_the_saved_host()
    {
        var controller = await Start();
        Assert.False(_view.Enabled.GetValueOrDefault(CommandId.SaveHost));
        var login = _services.Ssh.Login;
        _services.Ssh.Login = (_, _) => throw new SshException(SshFailure.Other, "mock");
        controller.Open(new Destination("river", "ann"));
        Until(() => _view.Enabled.GetValueOrDefault(CommandId.ConnectAgain));
        Assert.True(_view.Enabled.GetValueOrDefault(CommandId.SaveHost));

        _view.Choose(CommandId.SaveHost);
        var window = _view.HostsPanel.Window!;
        Assert.Equal(new HostEditForm("river", "river", "ann", ""), window.Form);
        window.Submit(window.Form with { Name = "me:flagword@river" });
        Assert.Equal(Messages.Get(UiText.HostNameLikeLogin), window.Error);
        window.Submit(window.Form with { Name = "River", Port = "2200" });
        Until(() => window.IsClosed);

        Until(() => !_view.Enabled.GetValueOrDefault(CommandId.SaveHost));
        Assert.Equal("River", _view.Sessions[0].Title);
        _services.Ssh.Login = login;
        _view.Choose(CommandId.ConnectAgain);
        Assert.Equal(2200, (await Connect()).Port);
    }

    /// <summary>The user can be <c>name:password</c>, typed by mistake.</summary>
    [Fact]
    public async Task A_user_with_a_colon_does_not_reach_the_edit_window()
    {
        (await Start()).Open(new Destination("river", "me:flagword"));
        await Connect();
        Until(() => _view.Enabled.GetValueOrDefault(CommandId.SaveHost));

        _view.Choose(CommandId.SaveHost);

        Assert.Equal(new HostEditForm("river", "river", "", ""), _view.HostsPanel.Window!.Form);
    }

    private async Task<MainController> Start()
    {
        await _services.App.Hosts.UpdateAsync(_ => new HostList([_web], [_gate]));
        return new MainController(_view, _services.App);
    }

    private string? Submit(ConnectForm form)
    {
        _view.Choose(CommandId.Connect);
        return _view.Submit!(form);
    }

    private async Task<SshTarget> Connect()
    {
        await Task.Run(_services.Ssh.NextConnection);
        return _services.Ssh.Target!;
    }

    private void Until(Func<bool> condition) => _services.Ui.RunUntil(condition);
}
