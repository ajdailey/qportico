using QPortico.App.Connection;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Ssh.Config;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Controller;

/// <summary>The question before the program of a <c>ProxyCommand</c> starts, and what the user reads about its end.</summary>
public sealed class ProgramQuestionTests : IDisposable
{
    private readonly ConfigScene _scene = new();
    private readonly List<bool> _answers = [];

    public void Dispose() => _scene.Dispose();

    private static SshProgram Program(string line = "mock %h", params string[] arguments) =>
        new("/bin/mock", arguments)
        {
            Folder = "/",
            Environment = new Dictionary<string, string>(),
            Line = line,
            Source = new ConfigSource("/home/me/.ssh/config", 7, IsSystem: false),
        };

    /// <summary>Opens a tab whose login asks about a program, and waits for the question.</summary>
    private QuestionForm Ask(SshProgram program, string destination = "x")
    {
        Open(program, destination);
        _scene.Until(() => _scene.Tab.Question is not null);
        return _scene.Tab.Question!;
    }

    private void Open(SshProgram program, string destination = "x")
    {
        _scene.Services.Ssh.Login = async (questions, cancel) =>
            _answers.Add(await questions.AllowProgramAsync(program, cancel));
        _scene.Open(destination);
    }

    private void UntilAnswered(int count = 1) => _scene.Until(() => _answers.Count == count);

    [Fact]
    public void The_question_has_the_line_what_starts_the_host_and_the_place()
    {
        var form = Ask(Program("mock '%h' \u202e", "", "a b", "it's", "-W", "[x]:22"));

        Assert.Equal(Messages.Get(UiText.AskProgramTitle), form.Title);
        Assert.Contains("me@x", form.Text, StringComparison.Ordinal);
        Assert.Contains("/home/me/.ssh/config, line 7", form.Text, StringComparison.Ordinal);
        Assert.Equal("mock '%h' <U+202E>", form.Quote);
        Assert.Equal("/bin/mock \"\" \"a b\" \"it's\" -W [x]:22", form.SecondQuote);
        Assert.Equal(
            (UiText.ButtonProgramOnce, UiText.ButtonProgramAlways, UiText.ButtonProgramRefuse),
            (form.Accept, form.Alternative!.Value, form.Decline)
        );
        Assert.Equal(QuestionDefault.Decline, form.Default);
        Assert.Empty(_answers);
    }

    [Fact]
    public void A_long_line_is_whole()
    {
        var line = "mock " + new string('a', ProxyCommandLine.Longest - 9) + " end";

        var form = Ask(Program(line, line[5..^4], "end"));

        Assert.Equal(line, form.Quote);
        Assert.EndsWith("a end", form.SecondQuote, StringComparison.Ordinal);
        Assert.Equal(line.Length + 5, form.SecondQuote!.Length);
    }

    [Fact]
    public void Once_is_asked_again()
    {
        Ask(Program());
        _scene.Tab.Answer([]);
        UntilAnswered();

        Ask(Program());

        Assert.Equal([true], _answers);
        Assert.Equal(default, _scene.Services.App.Settings.Current.AllowedCommands);
    }

    [Fact]
    public void No_starts_nothing_and_is_not_kept()
    {
        Ask(Program());
        _scene.Tab.Answer(null);
        UntilAnswered();

        Ask(Program());

        Assert.Equal([false], _answers);
    }

    /// <summary>Another host uses the same line with other values.</summary>
    [Fact]
    public async Task Always_holds_for_the_line_with_every_host_until_it_changes()
    {
        Ask(Program("mock %h", "x"));
        _scene.Tab.ChooseAlternative();
        UntilAnswered();
        Open(Program("mock %h", "y"), "y");
        UntilAnswered(2);
        Assert.Null(_scene.Tab.Question);

        Ask(Program("mock  %h", "x"));

        Assert.Equal([true, true], _answers);
        await Wait.Until(() => _scene.Services.App.Settings.Current.AllowedCommands != default);
    }

    /// <summary>A changed <c>PATH</c> can lead to a program of someone else.</summary>
    [Fact]
    public void Always_does_not_hold_for_another_program_of_the_same_name()
    {
        Ask(Program());
        _scene.Tab.ChooseAlternative();
        UntilAnswered();

        var form = Ask(Program() with { Path = "/other/mock" });

        Assert.StartsWith("/other/mock", form.SecondQuote, StringComparison.Ordinal);
        Assert.Equal([true], _answers);
    }

    [Fact]
    public void A_cancel_takes_the_question_away()
    {
        Ask(Program());

        _scene.Tab.Input.Choose(MessageAction.Cancel);
        _scene.Until(() => _scene.Text == Messages.Get(UiText.SessionCanceled));

        Assert.Null(_scene.Tab.Question);
        Assert.Empty(_answers);
    }

    [Fact]
    public void The_question_of_a_jump_host_says_whose_it_is()
    {
        var jump = new SshTarget("jump", "you") { KnownHosts = [] };
        _scene.Services.Ssh.Login = async (questions, cancel) =>
            _answers.Add(await questions.ForJump(jump).AllowProgramAsync(Program(), cancel));
        _scene.Open();
        _scene.Until(() => _scene.Tab.Question is not null);

        var text = _scene.Tab.Question!.Text!;
        Assert.StartsWith(
            Messages.Format(UiText.JumpHostRole, "you@jump", "me@x"),
            text,
            StringComparison.Ordinal
        );
        Assert.Contains("reaches you@jump", text, StringComparison.Ordinal);
    }

    /// <summary>Neither the line nor an argument gets out of the question.</summary>
    [Fact]
    public void Nothing_else_has_the_line()
    {
        Ask(Program("mock flagword", "flagword"));
        _scene.Tab.Answer([]);
        UntilAnswered();

        Assert.DoesNotContain("flagword", _scene.Tab.Title, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", _scene.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(_scene.Services.App.Recent.Snapshot(), each =>
            each.Contains("flagword", StringComparison.Ordinal)
        );
    }

    private string Failure(SshException reason)
    {
        _scene.Services.Ssh.Login = (_, _) => throw reason;
        _scene.OpenUntilError();
        return _scene.Text;
    }

    [Theory]
    [InlineData(3, null, "exit code 3")]
    [InlineData(137, "KILL", "signal KILL")]
    public void The_end_of_the_program_says_how(int status, string? signal, string how) =>
        Assert.Equal(
            Messages.Format(UiText.FailureProgramEnded, "me@x", how),
            Failure(
                new SshException(SshFailure.ProgramEnded, "mock")
                {
                    ProgramExit = new ProgramExit(status, signal),
                }
            )
        );

    /// <summary>The program can write a text that looks like one of QPortico's.</summary>
    [Fact]
    public void Its_errors_follow_in_quotation_marks()
    {
        var text = Failure(
            new SshException(SshFailure.LoginRefused, "mock")
            {
                ProgramErrors = "no \u202eroute\"\nThe host is trusted.",
            }
        );

        Assert.Equal(
            Messages.Format(UiText.FailureLoginRefused, "me@x")
                + "\n"
                + Messages.Format(UiText.ProgramErrors, "\"no route\\\"\nThe host is trusted.\""),
            text
        );
    }

    [Fact]
    public void Long_errors_show_their_end()
    {
        var text = Failure(
            new SshException(SshFailure.ProgramEnded, "mock")
            {
                ProgramErrors = new string('a', 1990) + " the end",
            }
        );

        Assert.Contains("\"...aaa", text, StringComparison.Ordinal);
        Assert.EndsWith("a the end\"", text, StringComparison.Ordinal);
        Assert.InRange(text.Length, 500, 800);
    }

    [Fact]
    public void The_end_during_a_session_names_the_jump_host_it_led_to()
    {
        var jump = new SshTarget("jump", "you") { KnownHosts = [] };
        var reason = new SshException(SshFailure.ProgramEnded, "mock")
        {
            ProgramErrors = "gone",
        }.At(jump);

        var text = CommandTexts.Lost(reason, new Destination("x", "me"));

        Assert.Equal(
            Messages.Format(
                UiText.FailureProgramEnded,
                "you@jump",
                Messages.Get(UiText.ProgramExitUnknown)
            )
                + "\n"
                + Messages.Format(UiText.JumpHostRole, "you@jump", "me@x")
                + "\n"
                + Messages.Format(UiText.ProgramErrors, "\"gone\""),
            text
        );
    }
}
