using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

/// <summary>Messages that come between the others, too often, or out of their place.</summary>
public sealed class LoginMessageTests
{
    [Fact]
    public async Task Eight_banners_are_shown_and_the_rest_leaves_one_line()
    {
        await using var scene = new LoginScene();
        await scene.StartAsync();
        for (var i = 0; i < 20; i++)
        {
            await scene.Host.SendAsync(LoginScene.Banner($"notice {i}\u001B\n"));
        }
        await scene.SucceedAsync();

        Assert.Equal(
            Enumerable.Range(0, 8).Select(i => $"notice {i}\uFFFD\n"),
            scene.Questions.Banners
        );
        Assert.Single(scene.Log.Lines, line =>
            line.Contains("banner", StringComparison.OrdinalIgnoreCase)
        );
    }

    [Theory]
    [InlineData("success")]
    [InlineData("methods")]
    [InlineData("question")]
    [InlineData("other service")]
    public async Task An_answer_nobody_asked_for_ends_the_login(string kind)
    {
        await using var scene = new LoginScene { Credentials = [new SshPasswordCredential()] };
        scene.Begin();
        await scene.Host.StartAsync();
        await scene.Host.ReplyAsync();
        await scene.Host.NewKeysAsync();
        await scene.Host.ReadAsync(MessageType.ServiceRequest);

        await scene.Host.SendAsync(
            kind switch
            {
                "success" => [MessageType.LoginSuccess],
                "methods" =>
                [
                    MessageType.LoginFailure,
                    .. Wired.Strings("password"u8.ToArray()),
                    0,
                ],
                "question" => LoginScene.Ask("", "", "Code"),
                _ => [MessageType.ServiceAccept, .. Wired.Strings("ssh-connection"u8.ToArray())],
            }
        );

        await scene.FailAsync(SshFailure.Other);
        Assert.Single(scene.Questions.Asked);
    }

    [Theory]
    [InlineData("question")]
    [InlineData("service")]
    [InlineData("long success")]
    public async Task A_message_that_is_no_answer_ends_the_login(string kind)
    {
        await using var scene = new LoginScene { Credentials = [new SshInteractiveCredential()] };
        await scene.StartAsync();

        await (
            kind switch
            {
                "question" => scene.Host.SendAsync(LoginScene.Ask("", "", "Code")),
                "service" => scene.Host.SendAcceptAsync(),
                _ => scene.Host.SendAsync([MessageType.LoginSuccess, 0]),
            }
        );

        await scene.FailAsync(SshFailure.Other);
        Assert.Single(scene.Questions.Asked);
    }

    [Fact]
    public async Task New_keys_during_a_login_change_nothing()
    {
        await using var scene = new LoginScene
        {
            Credentials = [new SshPasswordCredential()],
            Questions = new Questions
            {
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
        await scene.StartAsync();
        await scene.Host.RenewAsync();
        await scene.RefuseAsync(LoginScene.Password);
        Assert.Equal("right", (await scene.ReadAsync()).Password);

        await scene.SucceedAsync();
    }

    [Fact]
    public async Task A_host_without_a_common_key_exchange_learns_nothing()
    {
        await using var scene = new LoginScene();
        scene.Host.Init = scene.Host.Init with { KeyExchanges = ["mock-kex"] };
        scene.Begin();
        await scene.Host.StartAsync();

        var e = await scene.FailAsync(SshFailure.NoCommonAlgorithm);

        Assert.Equal(["mock-kex"], e.Mismatch!.Offered);
        Assert.Empty(scene.Questions.Asked);
    }

    [Theory]
    [InlineData("SSH-1.5-Mock", "SSH-1.5-Mock")]
    [InlineData("SSH-3.0-Mo\u001Bck", "SSH-3.0-Mo\uFFFDck")]
    public async Task A_host_of_another_version_is_named(string line, string shown)
    {
        await using var scene = new LoginScene();
        scene.Begin();
        await scene.Host.SendRawAsync(System.Text.Encoding.ASCII.GetBytes(line + "\r\n"));

        var e = await Assert.ThrowsAsync<SshException>(() => scene.Login.Bounded());

        Assert.Equal(SshFailure.UnsupportedVersion, e.Failure);
        Assert.Equal(shown, e.HostVersion);
    }
}
