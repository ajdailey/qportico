using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user reads when a login fails.</summary>
public sealed class SessionFailureTests : IDisposable
{
    private readonly Services _services = new();
    private readonly FakeMainView _view = new();
    private readonly MainController _controller;

    public SessionFailureTests() => _controller = new MainController(_view, _services.App);

    public void Dispose()
    {
        _view.CloseNow();
        _services.Dispose();
    }

    private FakeSessionView Tab => _view.Sessions[^1];

    [Theory]
    [InlineData(SshFailure.HostKeyChanged)]
    [InlineData(SshFailure.HostKeyRevoked)]
    public void A_changed_key_shows_the_host_and_fingerprint_and_no_way_to_trust_it(
        SshFailure failure
    )
    {
        _services.Ssh.Login = (_, _) =>
            throw new SshException(failure, "detail") { HostKey = FakeSsh.HostKey };
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);

        Assert.Contains("me@river", Tab.Message!.Text, StringComparison.Ordinal);
        Assert.Contains("SHA256:abc", Tab.Message.Text, StringComparison.Ordinal);
        Assert.Equal([MessageAction.ConnectAgain, MessageAction.CloseTab], Tab.Message.Actions);
        Assert.Null(Tab.Question);
    }

    [Fact]
    public void Every_failure_has_a_text_of_its_own()
    {
        var texts = new HashSet<string>();
        foreach (
            var failure in Enum.GetValues<SshFailure>().Except([SshFailure.AddressUnavailable])
        )
        {
            _services.Ssh.Login = (_, _) => throw new SshException(failure, "why\u001b[2J");
            _controller.Open(Destination.Parse("river")!);
            _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);
            Assert.True(texts.Add(Tab.Message!.Text), failure.ToString());
            // The exception's message is for the log.
            Assert.DoesNotContain("why", Tab.Message.Text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refused_login_says_when_a_proxy_kept_Kerberos_out(bool isSkipped)
    {
        var text = FailureText(
            new SshException(SshFailure.LoginRefused, "mock") { HasSkippedKerberos = isSkipped }
        );

        Assert.StartsWith("me@river did not accept", text, StringComparison.Ordinal);
        Assert.Equal(
            isSkipped,
            text.Contains("\nKerberos was not used, because", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void An_unreadable_known_hosts_file_is_named() =>
        Assert.Equal(
            "QPortico cannot read the known-hosts file /home/me/.ssh/known_hosts, so it cannot "
                + "check the key of me@river and did not connect. Correct the file or its "
                + "permissions, then connect again. For the reason, see Help > Show Log.",
            FailureText(
                new SshException(SshFailure.KnownHostsUnreadable, "mock")
                {
                    FilePath = "/home/me/.ssh/known_\u202ehosts",
                }
            )
        );

    [Fact]
    public void An_unusable_file_of_revoked_keys_is_named() =>
        Assert.StartsWith(
            "QPortico cannot use the file of revoked keys /mock/revoked, so it cannot check the key of me@river",
            FailureText(
                new SshException(SshFailure.RevokedKeysUnreadable, "mock")
                {
                    FilePath = "/mock/re\u202evoked",
                }
            ),
            StringComparison.Ordinal
        );

    [Fact]
    public void The_time_and_the_version_of_a_failure_are_in_its_text()
    {
        Assert.StartsWith(
            "me@river did not answer within 15 s. Check",
            FailureText(
                new SshException(SshFailure.TimedOut, "mock") { Limit = TimeSpan.FromSeconds(15) }
            ),
            StringComparison.Ordinal
        );
        Assert.EndsWith(
            " It names itself: SSH-1.5-mock",
            FailureText(
                new SshException(SshFailure.UnsupportedVersion, "mock")
                {
                    HostVersion = "SSH-1.5-mock\u001b",
                }
            ),
            StringComparison.Ordinal
        );
    }

    private string FailureText(SshException failure)
    {
        _services.Ssh.Login = (_, _) => throw failure;
        _controller.Open(Destination.Parse("river")!);
        _services.Ui.RunUntil(() => Tab.Message?.Severity == MessageSeverity.Error);
        return Tab.Message!.Text;
    }
}
