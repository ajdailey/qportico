using System.Net;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;

namespace QPortico.App.Tests.Controller;

/// <summary>The tunnels of the SSH configuration.</summary>
public sealed class SessionTunnelTests : IDisposable
{
    private readonly ConfigScene _scene = new();

    public void Dispose() => _scene.Dispose();

    private void UntilText(string part) =>
        _scene.Until(() => _scene.Text.Contains(part, StringComparison.Ordinal));

    [Fact]
    public void They_are_listed_while_the_session_runs()
    {
        _scene.Services.Config.User(
            "LocalForward 8080 db.example:5432",
            "RemoteForward 0 web.example:80",
            "DynamicForward 1080"
        );
        _scene.Connect();

        string[] lines =
        [
            Messages.Format(UiText.TunnelLocal, "localhost:8080", "db.example:5432"),
            Messages.Format(UiText.TunnelRemote, "localhost:40000", "web.example:80"),
            Messages.Format(UiText.TunnelDynamic, "localhost:1080"),
        ];
        _scene.Until(() => lines.All(_scene.Text.Contains));
        Assert.StartsWith(
            Messages.Format(UiText.SessionTunnels, ""),
            _scene.Text,
            StringComparison.Ordinal
        );
        Assert.Equal(MessageSeverity.Information, _scene.Tab.Message!.Severity);

        _scene.End();
        Assert.Equal(Messages.Get(UiText.SessionEnded), _scene.Text);
    }

    [Theory]
    [InlineData("LocalForward *:8080 db:1", "*:8080 on this")]
    [InlineData("LocalForward lan:8080 db:1", "192.0.2.1:8080, [2001:db8::1]:8080 on this")]
    [InlineData("LocalForward both:8080 db:1", "127.0.0.1:8080, 192.0.2.1:8080 on this")]
    [InlineData("DynamicForward :1080", "*:1080 on this")]
    [InlineData("LocalForward 192.0.2.1:8080 db:1", "192.0.2.1:8080")]
    [InlineData("DynamicForward [::]:1080", "[::]:1080")]
    [InlineData("RemoteForward *:8080 db:1", "*:8080 on the host")]
    [InlineData("RemoteForward river:8080 db:1", "river:8080")]
    public void One_for_other_computers_warns(string line, string listening)
    {
        _scene.Services.Config.User(line);
        _scene.Connect();
        UntilText(listening);

        Assert.Equal(MessageSeverity.Warning, _scene.Tab.Message!.Severity);
        Assert.StartsWith(
            Messages.Format(UiText.SessionTunnelsForOthers, ""),
            _scene.Text,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("LocalForward localhost:8080 db:1")]
    [InlineData("LocalForward here:8080 db:1")]
    [InlineData("LocalForward 127.0.0.2:8080 db:1")]
    [InlineData("LocalForward [::1]:8080 db:1")]
    [InlineData("RemoteForward localhost:8080 db:1")]
    public void One_for_this_computer_does_not_warn(string line)
    {
        _scene.Services.Config.User(line);
        _scene.Connect();
        UntilText(":8080");

        Assert.Equal(MessageSeverity.Information, _scene.Tab.Message!.Severity);
    }

    [Fact]
    public async Task One_that_fails_is_named_and_the_session_goes_on()
    {
        _scene.Services.Config.User(
            "LocalForward 8080 db:1",
            "LocalForward lan:8081 db:1",
            "LocalForward 8082 db:1"
        );
        _scene.Services.Ssh.OpenTunnel = (tunnel, _) =>
            !tunnel.Contains("8082", StringComparison.Ordinal)
                ? throw new SshException(SshFailure.AddressUnavailable, "in use")
                : Task.CompletedTask;
        _scene.Connect();
        UntilText(":8082");

        Assert.Equal(MessageSeverity.Warning, _scene.Tab.Message!.Severity);
        Assert.StartsWith(
            Messages.Format(
                UiText.SessionTunnelsFailed,
                Messages.Format(UiText.TunnelLocal, "localhost:8080", "db:1")
                    + "\n"
                    + Messages.Format(UiText.TunnelLocal, "lan:8081", "db:1")
            ),
            _scene.Text,
            StringComparison.Ordinal
        );
        var connection = _scene.Services.Ssh.NextConnection();
        Assert.Equal(
            ["local localhost:8080 db:1", "local lan:8081 db:1", "local localhost:8082 db:1"],
            connection.Asked
        );
        (await connection.Shell).End(null);
        await connection.Disposed.Task.WaitAsync(
            TestSettings.Bound,
            TestContext.Current.CancellationToken
        );
        Assert.True(Assert.Single(connection.Tunnels).IsDisposed);
        _scene.Until(() =>
            _scene.Text.StartsWith(Messages.Get(UiText.SessionEnded), StringComparison.Ordinal)
        );
        // Only the failures still matter.
        Assert.Contains(":8081", _scene.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(":8082", _scene.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// The state's warning, about the key exchange, and the first tunnel were read. Only the second tunnel is news.
    /// </summary>
    [Fact]
    public void One_that_opens_late_does_not_bring_a_dismissed_message_back()
    {
        var late = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _scene.Services.Ssh.KeyExchange = "curve25519-sha256";
        _scene.Services.Config.User("LocalForward 8080 db:1", "LocalForward 8081 db:1");
        _scene.Services.Ssh.OpenTunnel = (tunnel, cancel) =>
            tunnel.Contains("8081", StringComparison.Ordinal)
                ? late.Task.WaitAsync(cancel)
                : Task.CompletedTask;
        _scene.Connect();
        UntilText(":8080");
        Assert.Contains("quantum", _scene.Text, StringComparison.Ordinal);

        _scene.Tab.Input.Choose(MessageAction.Dismiss);
        Assert.Null(_scene.Tab.Message);
        late.SetResult();
        UntilText(":8081");

        Assert.Equal(
            Messages.Format(
                UiText.SessionTunnels,
                Messages.Format(UiText.TunnelLocal, "localhost:8081", "db:1")
            ),
            _scene.Text
        );
        Assert.Equal(MessageSeverity.Information, _scene.Tab.Message!.Severity);

        // The next state has not been read.
        _scene.End();
    }

    /// <summary>A name would hide that an address is missing.</summary>
    [Theory]
    [InlineData("127.0.0.1:80", "127.0.0.1:80")]
    [InlineData("0.0.0.0:80", "0.0.0.0:80")]
    [InlineData("127.0.0.1:80 192.0.2.1:80", "127.0.0.1:80, 192.0.2.1:80")]
    [InlineData("[::1]:80 127.0.0.1:80", "localhost:80")]
    public void Its_addresses_are_shown_as_they_are(string addresses, string shown)
    {
        var forward = new ConfigForward(ConfigForwardKind.Dynamic, "name", 80, null, 0);
        IPEndPoint[] listening = [.. addresses.Split(' ').Select(IPEndPoint.Parse)];

        var (text, _) = Assert.Single(
            TunnelTexts.All([new TunnelResult(forward, listening)], isConnected: true)
        );

        Assert.EndsWith(
            "\n" + Messages.Format(UiText.TunnelDynamic, shown),
            text,
            StringComparison.Ordinal
        );
    }

    /// <summary>A host that does not answer for a tunnel holds up neither the shell nor the end.</summary>
    [Fact]
    public async Task One_that_never_opens_holds_nothing_up()
    {
        _scene.Services.Config.User("RemoteForward 8080 db:1");
        _scene.Services.Ssh.OpenTunnel = (_, cancel) => Task.Delay(Timeout.Infinite, cancel);
        _scene.Connect();
        var connection = _scene.Services.Ssh.NextConnection();

        (await connection.Shell).End(null);
        _scene.Until(() => _scene.Text == Messages.Get(UiText.SessionEnded));

        await connection.Disposed.Task.WaitAsync(
            TestSettings.Bound,
            TestContext.Current.CancellationToken
        );
    }
}
