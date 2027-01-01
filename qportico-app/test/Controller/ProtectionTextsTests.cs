using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.Session;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user reads about the protection of a connection.</summary>
public sealed class ProtectionTextsTests
{
    private const string _hybrid = "mlkem768x25519-sha256";

    private static readonly SshWeakness[] _weak =
    [
        new(SshAlgorithmKind.HostKey, "ssh-rsa"),
        new(SshAlgorithmKind.LoginSignature, "ssh-rsa"),
        new(SshAlgorithmKind.HostKeySize, "1024"),
    ];

    [Fact]
    public void A_direct_connection_with_weak_algorithms_has_a_warning_that_names_each_once()
    {
        var message = Message(_hybrid, _weak);

        Assert.Equal(
            "This connection uses weak algorithms: ssh-rsa, RSA host key with only 1024 bits. "
                + "Someone on the network could have a better chance to read or change it. "
                + "Ask the administrator of the host to update the SSH server or its key.",
            message!.Text
        );
        Assert.Equal(MessageSeverity.Warning, message.Severity);
        Assert.Equal([MessageAction.Dismiss], message.Actions);
    }

    [Fact]
    public void A_classical_key_exchange_and_weak_algorithms_share_one_warning()
    {
        var text = Message("old-exchange", _weak)!.Text;

        Assert.Contains("agreed only to old-exchange.", text, StringComparison.Ordinal);
        Assert.Contains("uses weak algorithms: ssh-rsa,", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_alone_does_not_name_the_other()
    {
        Assert.Null(Message(_hybrid, []));
        Assert.DoesNotContain("weak", Message("old-exchange", [])!.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("quantum", Message(_hybrid, _weak)!.Text, StringComparison.Ordinal);
    }

    private static SessionMessage? Message(string exchange, SshWeakness[] weak) =>
        NoticeTexts.Message(
            new SessionConnected(
                new(exchange, "aes256-gcm@openssh.com", FakeSsh.HostKey) { Weak = weak }
            ),
            new Destination("host", null, 22),
            new LoginNotices()
        );
}
