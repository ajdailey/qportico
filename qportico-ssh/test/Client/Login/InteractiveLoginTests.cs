using QPortico.Core.Ssh;
using QPortico.Ssh.Tests.Fixture;

namespace QPortico.Ssh.Tests.Client.Login;

public sealed class InteractiveLoginTests
{
    [Fact]
    public async Task The_texts_of_the_host_are_cleaned_and_the_answers_keep_their_order()
    {
        var requests = new List<SshInteractiveRequest>();
        await using var scene = Create(request =>
        {
            requests.Add(request);
            return ["one", "two"];
        });
        await scene.StartAsync(LoginScene.Interactive);
        Assert.Equal(LoginScene.Interactive, (await scene.ReadAsync()).Method);
        await scene.Host.SendAsync(
            LoginScene.Ask("T\u001B[2J", "I\u202E", "A\u0007", new string('x', 4_096))
        );
        Assert.Equal(["one", "two"], await scene.ReadAnswersAsync());
        await scene.SucceedAsync();

        var asked = Assert.Single(requests);
        Assert.Equal(("T\uFFFD[2J", "I\uFFFD"), (asked.Title, asked.Instruction));
        Assert.Equal(
            ["A\uFFFD", new string('x', 4_096)],
            asked.Questions.Select(each => each.Text)
        );
        Assert.All(asked.Questions, each => Assert.True(each.Secret));
        Assert.All(scene.Questions.Texts, text =>
            Assert.All(text, each => Assert.Equal('\0', each))
        );
    }

    [Fact]
    public async Task After_a_part_of_the_login_the_user_is_not_asked_the_same_again()
    {
        await using var scene = Create(_ => ["one"]);
        await scene.StartAsync(LoginScene.Interactive);
        await scene.ReadAsync();
        await scene.Host.SendAsync(LoginScene.Ask("", "", "Code"));
        await scene.ReadAnswersAsync();

        await scene.AcceptPartAsync(LoginScene.Interactive);

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    [Fact]
    public async Task A_request_without_a_text_is_answered_without_the_user()
    {
        await using var scene = Create(_ => throw new InvalidOperationException("asked"));
        await scene.StartAsync(LoginScene.Interactive);
        await scene.ReadAsync();

        for (var i = 0; i < 20; i++)
        {
            await scene.Host.SendAsync(LoginScene.Ask("", ""));
            Assert.Empty(await scene.ReadAnswersAsync());
        }
        await scene.Host.SendAsync(LoginScene.Ask("", ""));

        await scene.FailAsync(SshFailure.Other);
    }

    [Fact]
    public async Task Too_many_questions_at_once_end_the_login_before_any_is_asked()
    {
        await using var scene = Create(_ => throw new InvalidOperationException("asked"));
        await scene.StartAsync(LoginScene.Interactive);
        await scene.ReadAsync();
        await scene.Host.SendAsync(LoginScene.Ask("", "", [.. Enumerable.Repeat("question", 33)]));

        await scene.FailAsync(SshFailure.Other);
    }

    [Fact]
    public async Task Three_refused_rounds_are_the_end()
    {
        await using var scene = Create(_ => ["wrong"]);
        await scene.StartAsync(LoginScene.Interactive);
        for (var round = 0; round < 3; round++)
        {
            await scene.ReadAsync();
            await scene.Host.SendAsync(LoginScene.Ask("", "", "Code"));
            await scene.ReadAnswersAsync();
            await scene.RefuseAsync(LoginScene.Interactive);
        }

        await scene.FailAsync(SshFailure.LoginRefused);
    }

    [Fact]
    public async Task Without_an_answer_the_next_credential_has_its_turn()
    {
        await using var scene = Create(_ => null, new SshPasswordCredential());
        await scene.StartAsync(LoginScene.Interactive, LoginScene.Password);
        await scene.ReadAsync();
        await scene.Host.SendAsync(LoginScene.Ask("", "", "Code"));

        Assert.Equal("right", (await scene.ReadAsync()).Password);
        await scene.SucceedAsync();
    }

    /// <summary>An error of the application must not put an answer under another question.</summary>
    [Fact]
    public async Task Answers_that_do_not_match_the_questions_are_not_sent()
    {
        await using var scene = Create(_ => ["one", "two"]);
        await scene.StartAsync(LoginScene.Interactive);
        await scene.ReadAsync();
        await scene.Host.SendAsync(LoginScene.Ask("", "", "Code"));

        await scene.FailAsync(SshFailure.Other);
        Assert.All(scene.Questions.Texts, text =>
            Assert.All(text, each => Assert.Equal('\0', each))
        );
    }

    private static LoginScene Create(
        Func<SshInteractiveRequest, IReadOnlyList<string>?> answer,
        params SshCredential[] more
    ) =>
        new()
        {
            Credentials = [new SshInteractiveCredential(), .. more],
            Questions = new Questions
            {
                Answer = answer,
                Passwords = ["right"],
                Trust = (_, _) => ValueTask.FromResult(SshTrust.Once),
            },
        };
}
