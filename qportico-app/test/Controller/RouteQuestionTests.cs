using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.Config;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>The question before a connection without lines that could have changed the route.</summary>
public sealed class RouteQuestionTests : IDisposable
{
    private readonly ConfigScene _scene = new();

    public void Dispose() => _scene.Dispose();

    private MockConfigFiles Files => _scene.Services.Config;

    private string Place(int line) => Messages.Format(UiText.ConfigPlace, Files.UserFile, line);

    /// <summary>Opens a tab and waits for the question. Nothing may be connected then.</summary>
    private QuestionForm Ask(string destination = "x")
    {
        _scene.Open(destination);
        _scene.Until(() => _scene.Tab.Question is not null);
        Assert.Null(_scene.Services.Ssh.Target);
        return _scene.Tab.Question!;
    }

    [Theory]
    [InlineData(
        "Match host x exec \"mock flagword\"",
        "Match with exec never applies, because QPortico does not run the command"
    )]
    [InlineData("Match version *", "Match with version never applies")]
    [InlineData("ProxyJmp flagword", "ProxyJmp is not known")]
    [InlineData("CanonicalizeHostname yes", "CanonicalizeHostname is not supported")]
    public void The_question_names_the_line_and_the_host(string line, string what)
    {
        Files.User("User you", line, "ProxyJump flagword");
        if (!line.StartsWith("Match", StringComparison.Ordinal))
        {
            Files.User("User you", line);
        }

        var form = Ask();

        Assert.Equal(Messages.Get(UiText.AskRouteTitle), form.Title);
        Assert.Equal(Messages.Format(UiText.AskRouteText, "you@x"), form.Text);
        Assert.Equal($"{Place(2)}: {what}", form.Quote);
        Assert.Equal(
            (UiText.ButtonRouteAnyway, UiText.ButtonRouteStop, null),
            (form.Accept, form.Decline, form.Alternative)
        );
        Assert.Equal(QuestionDefault.Decline, form.Default);
        Assert.DoesNotContain(_scene.Services.App.Recent.Snapshot(), each =>
            each.Contains("flagword", StringComparison.Ordinal)
        );
    }

    /// <summary>These are left out on purpose, or stand in a block for another host.</summary>
    [Theory]
    [InlineData("Ciphers mock")]
    [InlineData("CanonicalizeHostname no")]
    [InlineData("IgnoreUnknown Mock*", "MockKeyword 1")]
    [InlineData("Match host other exec mock", "ProxyJump gate")]
    [InlineData("Host other", "ProxyJmp gate")]
    public void Other_lines_bring_no_question(params string[] lines)
    {
        Files.User(lines);

        _scene.Connect();

        Assert.Null(_scene.Tab.Question);
    }

    [Fact]
    public void A_no_connects_nothing_says_what_to_do_and_is_not_kept()
    {
        Files.User("ProxyJmp gate");
        Ask();

        _scene.Tab.Answer(null);
        _scene.Until(() => _scene.Tab.Message?.Severity == MessageSeverity.Error);

        Assert.Equal(
            Messages.Format(
                UiText.ConfigNotAllowed,
                "me@x",
                Messages.Format(UiText.ConfigNoteUnknown, Place(1), "ProxyJmp")
            ),
            _scene.Text
        );
        Assert.Equal(default, _scene.Services.App.Settings.Current.AllowedRoutes);
        _scene.Tab.Input.Choose(MessageAction.ConnectAgain);
        _scene.Until(() => _scene.Tab.Question is not null);
        Assert.Null(_scene.Services.Ssh.Target);
    }

    /// <summary>The user has read the line, so the message after the login has the other one only.</summary>
    [Fact]
    public void A_yes_connects_and_the_line_is_not_told_again()
    {
        Files.User("ProxyJmp gate", "Ciphers mock");
        Ask();

        _scene.Tab.Answer([]);
        _scene.UntilConnected();

        Assert.Contains($"{Place(2)}: Ciphers", _scene.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("ProxyJmp", _scene.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_yes_counts_for_every_host_and_later_runs_until_the_file_changes()
    {
        Files.User("ProxyJmp gate");
        Ask();
        _scene.Tab.Answer([]);
        _scene.UntilConnected();
        _scene.Connect("y");
        Assert.Equal("y", _scene.Services.Ssh.Target!.Host);
        // The user reads it at least after the login.
        Assert.Contains("ProxyJmp", _scene.Text, StringComparison.Ordinal);

        Files.User("ProxyJmp gate", "# changed");
        _scene.Open("z");
        _scene.Until(() => _scene.Tab.Question is not null);

        Assert.Equal("y", _scene.Services.Ssh.Target!.Host);
        _scene.View.CloseNow();
        await _scene.Services.App.Workers.CloseAsync(TestSettings.Bound);
        var saved = new SettingsStore(
            _scene.Services.Settings,
            OsTraits.Current,
            NullLogger.Instance
        ).Load();
        Assert.NotEqual(default, saved.AllowedRoutes);
        Assert.Equal(_scene.Services.App.Settings.Current.AllowedRoutes, saved.AllowedRoutes);
    }

    /// <summary>The yes was about other lines.</summary>
    [Fact]
    public void A_host_with_one_more_line_asks_again()
    {
        Files.User("ProxyJmp gate", "Host y", "Hostnme other");
        Ask();
        _scene.Tab.Answer([]);
        _scene.UntilConnected();

        _scene.Open("y");
        _scene.Until(() => _scene.Tab.Question is not null);

        Assert.Contains(
            $"{Place(3)}: Hostnme",
            _scene.Tab.Question!.Quote,
            StringComparison.Ordinal
        );
        Assert.Equal("x", _scene.Services.Ssh.Target!.Host);
    }

    [Fact]
    public void A_line_of_a_jump_host_brings_the_question_before_its_connection()
    {
        Files.User("Host x", "ProxyJump gate", "Host gate", "Match exec mock", "ProxyJump first");

        Assert.StartsWith($"{Place(4)}: ", Ask().Quote, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_of_the_computers_file_brings_the_question()
    {
        Files.Set(MockConfigFiles.ComputerFile, "Match exec mock");

        Assert.Contains(MockConfigFiles.ComputerFile, Ask().Quote, StringComparison.Ordinal);

        _scene.Tab.Answer([]);
        _scene.UntilConnected();
        Assert.Null(_scene.Tab.Message);
        // It was read, and the yes holds.
        _scene.Connect("y");
        Assert.Null(_scene.Tab.Message);
    }

    /// <summary>First the route, then the program that leads to the host.</summary>
    [Fact]
    public void It_comes_before_the_question_about_a_program()
    {
        Assert.SkipWhen(
            OperatingSystem.IsWindows(),
            "The line names a program of Linux and macOS."
        );
        Files.User("ProxyJmp gate", "ProxyCommand /bin/sh -c 'exit 0'");
        _scene.Services.Ssh.Login = async (questions, cancel) =>
            await questions.AllowProgramAsync(
                (SshProgram)_scene.Services.Ssh.Target!.Route!,
                cancel
            );

        Assert.Equal(Messages.Get(UiText.AskRouteTitle), Ask().Title);

        _scene.Tab.Answer([]);
        _scene.Until(() => _scene.Tab.Question is not null);
        Assert.Equal(Messages.Get(UiText.AskProgramTitle), _scene.Tab.Question!.Title);
    }

    [Fact]
    public void A_long_list_ends_with_the_number_of_the_others()
    {
        Files.User([.. Enumerable.Range(0, 150).Select(each => $"Mock{each} x")]);

        var lines = Ask().Quote!.Split('\n');

        Assert.Equal(ConfigTexts.MostNotes + 1, lines.Length);
        Assert.Equal(Messages.Format(UiText.ListMore, 150 - ConfigTexts.MostNotes), lines[^1]);
    }

    [Fact]
    public void The_text_of_the_file_is_cleaned()
    {
        Files.User("\"ProxyJmp\u202e\u2028\rall is fine\" gate");

        Assert.Equal($"{Place(1)}: ProxyJmp___all is fine is not known", Ask().Quote);
    }

    [Fact]
    public void A_cancel_takes_the_question_away()
    {
        Files.User("ProxyJmp gate");
        Ask();

        _scene.Tab.Input.Choose(MessageAction.Cancel);
        _scene.Until(() =>
            _scene.Text.StartsWith(Messages.Get(UiText.SessionCanceled), StringComparison.Ordinal)
        );

        Assert.Null(_scene.Tab.Question);
        Assert.Null(_scene.Services.Ssh.Target);
    }
}
