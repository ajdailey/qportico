using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.Command;
using QPortico.App.Config;
using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

/// <summary>What the user reads about the SSH configuration files.</summary>
public sealed class SessionConfigTests : IDisposable
{
    private readonly ConfigScene _scene = new();

    public void Dispose() => _scene.Dispose();

    [Fact]
    public void Typing_a_destination_reads_no_file()
    {
        _scene.View.Choose(CommandId.Connect);
        Assert.NotNull(_scene.View.Submit!(new ConnectForm("x", "me", "damaged")));

        Assert.Empty(_scene.Services.Config.Read);
        Assert.Empty(_scene.View.Sessions);
    }

    /// <summary>The window shows the attempt while the files are read, and can end it.</summary>
    [Fact]
    public async Task A_slow_file_can_be_canceled()
    {
        var gate = new TaskCompletionSource();
        _scene.Services.Config.Gate = gate.Task;
        _scene.Open("alias");
        // The worker posts nothing while the file holds it up.
        await _scene.Services.Config.Begun.Bounded();
        _scene.Until(() => _scene.Text == Messages.Format(UiText.SessionConnecting, "alias"));

        _scene.Tab.Input.Choose(MessageAction.Cancel);
        _scene.Until(() => _scene.Text == Messages.Get(UiText.SessionCanceled));

        Assert.Null(_scene.Services.Ssh.Target);
        gate.SetResult();
    }

    /// <summary>A password must not go to a host the user did not see.</summary>
    [Fact]
    public void A_question_names_the_real_host()
    {
        _scene.Services.Config.User(
            "Host alias",
            "Hostname river.example",
            "User you",
            "Port 2222"
        );
        _scene.Services.Ssh.Login = async (questions, cancel) =>
            (await questions.PasswordAsync(1, cancel))?.Dispose();
        _scene.Open("alias");
        _scene.Until(() => _scene.Tab.Question is not null);

        Assert.Equal(
            Messages.Format(UiText.AskPasswordTitle, "you@river.example:2222"),
            _scene.Tab.Question!.Title
        );
        Assert.Equal("you@river.example:2222", _scene.Tab.Title);
    }

    [Theory]
    [InlineData("ProxyCommand mock flagword | b", UiText.CommandNeedsShell)]
    [InlineData("ProxyCommand mock 'flagword", UiText.CommandUnfinished)]
    [InlineData("ProxyCommand mock %x flagword", UiText.CommandDamaged)]
    [InlineData("ProxyCommand %h flagword", UiText.CommandNoProgram)]
    [InlineData("ProxyCommand mock flagword", UiText.CommandNotFound)]
    [InlineData("Port flagword", UiText.ConfigDamaged)]
    public void A_line_that_ends_the_attempt_is_named(string line, UiText text)
    {
        _scene.Services.Config.User("# mock", line);
        _scene.OpenUntilError();

        Assert.Equal(
            Messages.Format(
                text,
                "x",
                Messages.Format(UiText.ConfigPlace, _scene.Services.Config.UserFile, 2)
            ),
            _scene.Text
        );
        Assert.Equal(
            [MessageAction.ConnectAgain, MessageAction.CloseTab],
            _scene.Tab.Message!.Actions
        );
        Assert.Null(_scene.Services.Ssh.Target);
        Assert.NotEmpty(_scene.Services.App.Recent.Snapshot());
        Assert.DoesNotContain(_scene.Services.App.Recent.Snapshot(), each =>
            each.Contains("flagword", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void The_words_of_a_refusal_are_cleaned()
    {
        _scene.Services.Config.User("RefuseConnection \"moved\u202e away\"");
        _scene.OpenUntilError();

        Assert.EndsWith("It says: moved away", _scene.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_loop_of_jump_hosts_is_named_before_anything_is_connected()
    {
        _scene.Services.Config.User("Host x", "ProxyJump one", "Host one", "ProxyJump x");
        _scene.OpenUntilError();

        Assert.Equal(Messages.Format(UiText.FailureJumpLoop, "x", "me@x"), _scene.Text);
        Assert.Null(_scene.Services.Ssh.Target);
    }

    [Fact]
    public void Lines_without_an_effect_are_told_once_in_a_session()
    {
        _scene.Services.Config.User("ForwardX11 yes", "Ciphers flagword", "BatchMode yes");
        _scene.Connect();

        Assert.Equal(MessageSeverity.Warning, _scene.Tab.Message!.Severity);
        Assert.Contains(", line 1: ForwardX11", _scene.Text, StringComparison.Ordinal);
        Assert.Contains(", line 2: Ciphers", _scene.Text, StringComparison.Ordinal);
        // It changes nothing the user has to know, so only the log has it.
        Assert.DoesNotContain("BatchMode", _scene.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("flagword", _scene.Text, StringComparison.Ordinal);

        _scene.End();
        _scene.Tab.Input.Choose(MessageAction.ConnectAgain);
        _scene.UntilConnected();
        Assert.Null(_scene.Tab.Message);
    }

    [Fact]
    public void A_long_list_of_lines_ends_with_their_number()
    {
        _scene.Services.Config.User([
            .. Enumerable
                .Range(0, ConfigTexts.MostNotes + 2)
                .Select(each => $"IdentityFile ~other/{each}"),
        ]);
        _scene.Connect();

        Assert.EndsWith(Messages.Format(UiText.ListMore, 2), _scene.Text, StringComparison.Ordinal);
    }

    /// <summary>A closed tab has told nobody, so the next connection says it.</summary>
    [Fact]
    public async Task A_line_of_the_computers_file_counts_as_told_only_once_it_has_shown()
    {
        _scene.Services.Config.Set(MockConfigFiles.ComputerFile, "ForwardX11 yes");
        _scene.Services.Ssh.Login = async (questions, cancel) =>
            (await questions.PasswordAsync(1, cancel))?.Dispose();
        _scene.Open();
        _scene.Until(() => _scene.Tab.Question is not null);
        _scene.Tab.Input.Choose(MessageAction.CloseTab);

        _scene.Services.Ssh.Login = (_, _) => Task.CompletedTask;
        _scene.Connect();

        Assert.Contains(", line 1: ForwardX11", _scene.Text, StringComparison.Ordinal);
        await Wait.Until(() => _scene.Services.App.Settings.Current.Seen != default);
    }

    [Fact]
    public async Task A_line_in_a_tab_that_is_not_selected_counts_as_told_once_it_is()
    {
        await ConnectBehindAsync();

        _scene.View.SelectNeighbor(1);

        await Wait.Until(() => _scene.Services.App.Settings.Current.Seen != default);
    }

    [Fact]
    public async Task A_line_in_a_tab_that_is_not_selected_does_not_count_as_told()
    {
        await ConnectBehindAsync();
        _scene.Services.Config.Set(MockConfigFiles.ComputerFile, "ForwardX11 yes");

        _scene.Connect("z");

        Assert.Contains(", line 1: ForwardX11", _scene.Text, StringComparison.Ordinal);
    }

    /// <summary>Logs in with a line without an effect in a tab, while another tab without one is selected.</summary>
    private async Task ConnectBehindAsync()
    {
        _scene.Services.Config.Set(MockConfigFiles.ComputerFile, "ForwardX11 yes");
        var login = new TaskCompletionSource();
        _scene.Services.Ssh.Login = (_, cancel) => login.Task.WaitAsync(cancel);
        _scene.Open();
        var first = _scene.Tab;
        await Wait.Until(() => _scene.Services.Ssh.Target is not null);
        _scene.Services.Config.Set(MockConfigFiles.ComputerFile);
        _scene.Open("y");
        login.SetResult();
        _scene.Until(() => first.Message?.Severity == MessageSeverity.Warning);
    }

    /// <summary>Another session and the next run are silent until the file changes.</summary>
    [Fact]
    public async Task The_computers_file_is_told_of_once_for_each_content()
    {
        _scene.Services.Config.Set(MockConfigFiles.ComputerFile, "ForwardX11 yes");
        _scene.Connect();
        Assert.Contains(", line 1: ForwardX11", _scene.Text, StringComparison.Ordinal);
        _scene.Connect("y");
        Assert.Null(_scene.Tab.Message);

        _scene.Services.Config.Set(MockConfigFiles.ComputerFile, "# changed", "ForwardX11 yes");
        _scene.Connect("z");
        Assert.Contains(", line 2: ForwardX11", _scene.Text, StringComparison.Ordinal);

        // The closing waits for the save.
        _scene.View.CloseNow();
        await _scene.Services.App.Workers.CloseAsync(TestSettings.Bound);
        var saved = new SettingsStore(
            _scene.Services.Settings,
            OsTraits.Current,
            NullLogger.Instance
        ).Load();
        Assert.NotEqual(default, saved.Seen);
        Assert.Equal(_scene.Services.App.Settings.Current.Seen, saved.Seen);
    }
}
