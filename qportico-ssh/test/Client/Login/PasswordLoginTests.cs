using System.Text;
using QPortico.Core.Ssh;
using QPortico.Ssh.Client.Wire;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

public sealed class PasswordLoginTests
{
    [Fact]
    public async Task The_host_can_demand_a_new_password()
    {
        await using var scene = Create(["old"], ["short", "new"]);
        await scene.StartAsync(LoginScene.Password);
        var first = await scene.ReadAsync();
        Assert.Equal(("old", false), (first.Password, first.Flag));

        await scene.Host.SendAsync(Demand("Too old\u202E\n"));
        var second = await scene.ReadAsync();
        await scene.Host.SendAsync(Demand("Too short"));
        var third = await scene.ReadAsync();
        await scene.SucceedAsync();

        Assert.Equal(("old", true, "short"), (second.Password, second.Flag, second.NewPassword));
        Assert.Equal(("old", true, "new"), (third.Password, third.Flag, third.NewPassword));
        Assert.Equal(
            ["password 1", "new password 1 Too old\uFFFD\n", "new password 2 Too short"],
            scene.Questions.Asked.Skip(1)
        );
        Assert.All(scene.Questions.Texts, text =>
            Assert.All(text, each => Assert.Equal('\0', each))
        );
    }

    [Fact]
    public async Task A_new_password_is_asked_three_times_at_most()
    {
        await using var scene = Create(["old"], ["a", "b", "c", "d"]);
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        foreach (var expected in (string[])["a", "b", "c"])
        {
            await scene.Host.SendAsync(Demand(""));
            Assert.Equal(expected, (await scene.ReadAsync()).NewPassword);
        }
        await scene.Host.SendAsync(Demand(""));

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    [Fact]
    public async Task Without_a_new_password_the_next_credential_has_its_turn()
    {
        using var key = TestKey.Ecdsa();
        await using var scene = Create(["old"], [], new SshSignerCredential(key));
        await scene.StartAsync(LoginScene.Password, LoginScene.PublicKey);
        await scene.ReadAsync();
        await scene.Host.SendAsync(Demand("Too old"));

        await scene.AcceptKeyAsync(await scene.ReadQueryAsync());
        await scene.ReadSignedAsync();
        await scene.SucceedAsync();
    }

    [Fact]
    public async Task A_password_is_not_asked_again_when_the_host_takes_none_any_more()
    {
        await using var scene = Create(["wrong", "right"], []);
        await scene.StartAsync(LoginScene.Password);
        await scene.ReadAsync();
        await scene.RefuseAsync(LoginScene.PublicKey);

        await scene.FailAsync(SshFailure.LoginRefused);
        Assert.Equal(["password 1"], scene.Questions.Asked.Skip(1));
    }

    /// <summary>The size of a packet shows on the wire.</summary>
    [Fact]
    public async Task The_length_of_a_password_does_not_show()
    {
        var sizes = new List<long>();
        await using var scene = Create(["a", new string('b', 60), new string('c', 120)], []);
        await scene.StartAsync(LoginScene.Password);
        for (var i = 0; i < 3; i++)
        {
            var before = scene.Host.Received;
            await scene.ReadAsync();
            sizes.Add(scene.Host.Received - before);
            await scene.RefuseAsync(LoginScene.Password);
        }

        await scene.FailAsync(SshFailure.LoginRefused);
        Assert.Single(sizes.Distinct());
    }

    [Fact]
    public async Task A_password_too_long_for_a_message_ends_the_login_and_is_cleared()
    {
        await using var scene = Create([new string('a', 70_000)], []);
        await scene.StartAsync(LoginScene.Password);

        await scene.FailAsync(SshFailure.Other);

        Assert.All(scene.Questions.Texts, text =>
            Assert.All(text, each => Assert.Equal('\0', each))
        );
    }

    private static byte[] Demand(string prompt) =>
        [MessageType.PasswordChangeRequest, .. Wired.Strings(Encoding.UTF8.GetBytes(prompt), [])];

    private static LoginScene Create(
        string[] passwords,
        string[] fresh,
        params SshCredential[] more
    ) =>
        new()
        {
            Credentials = [new SshPasswordCredential(), .. more],
            Questions = new Questions
            {
                Passwords = passwords,
                NewPasswords = fresh,
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
}
