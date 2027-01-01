using QPortico.Core.Ssh;

namespace QPortico.App.Tests.Controller;

/// <summary>The user of <c>name:password@host</c> holds a password, so no line of the log has a user.</summary>
public sealed class UserInLogTests : IDisposable
{
    private const string _typed = "me:flagword@x";

    private readonly ConfigScene _scene = new();

    public void Dispose() => _scene.Dispose();

    [Theory]
    [InlineData("x: not connected, ", "RefuseConnection away")]
    [InlineData(
        "The route to x:22 has x:22 twice.",
        "ProxyJump one",
        "Host one",
        "ProxyJump me:flagword@x"
    )]
    [InlineData("The route to x:22 has more than ", "ProxyJump a,b,c,d,e,f,g,h")]
    public void A_connection_that_never_starts(string expected, params string[] lines)
    {
        _scene.Services.Config.User(["Host x", .. lines]);
        _scene.Open(_typed);

        Check(expected);
    }

    [Fact]
    public void A_failed_login()
    {
        _scene.Services.Ssh.Login = (_, _) =>
            throw new SshException(SshFailure.LoginRefused, "mock reason");
        _scene.Open(_typed);

        Check("x: LoginRefused, mock reason");
    }

    [Fact]
    public void A_failure_that_nobody_expected()
    {
        _scene.Services.Ssh.Login = (_, _) => throw new InvalidOperationException("mock reason");
        _scene.Open(_typed);

        Check("Connecting to x failed");
    }

    [Theory]
    [InlineData("lost", "x: connection lost, ")]
    [InlineData("break;", "The terminal of x failed")]
    public async Task The_end_of_a_session(string how, string expected)
    {
        _scene.Connect(_typed);
        var host = await _scene.Services.Ssh.NextConnection().Shell;
        if (how == "lost")
        {
            host.Lose();
        }
        else
        {
            host.Send(how);
        }

        Check(expected);
    }

    /// <summary>Waits for a line, and checks all of them.</summary>
    private void Check(string expected)
    {
        var log = _scene.Services.App.Recent;
        _scene.Until(() =>
            log.Snapshot().Any(line => line.Contains(expected, StringComparison.Ordinal))
        );
        Assert.DoesNotContain(log.Snapshot(), line =>
            line.Contains("flagword", StringComparison.Ordinal)
            // What the emulator that fails quotes.
            || line.Contains("BLOCKTERM", StringComparison.Ordinal)
        );
    }
}
