using System.Text;
using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Security;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Session;

/// <summary>A session over a scripted host and emulator; the test is the UI thread.</summary>
public sealed class TerminalSessionTests : IDisposable, ISessionListener
{
    private readonly Services _services = new();
    private readonly List<SessionState> _states = [];
    private readonly List<string> _copied = [];
    private readonly SemaphoreSlim _settled = new(0);
    private readonly SemaphoreSlim _settling = new(0);
    private readonly TerminalSession _session;
    private SessionQuestion? _question;
    private int _updates;

    public TerminalSessionTests() =>
        _session = new TerminalSession(
            _services.App,
            new Destination("host", "me"),
            this,
            new FakePictures(),
            async stop =>
            {
                _settling.Release();
                await _settled.WaitAsync(stop);
            }
        );

    public void Dispose()
    {
        _services.Dispose();
        _settled.Dispose();
        _settling.Dispose();
    }

    void ISessionListener.BannerChanged(IReadOnlyList<HostBanner> banners) { }

    void ISessionListener.StateChanged(SessionState state) => _states.Add(state);

    void ISessionListener.Resolved(HostPlan plan) { }

    void ISessionListener.Noted(Action<LoginNotices> add) { }

    void ISessionListener.Asked(SessionQuestion question) => _question = question;

    void ISessionListener.Settled(SessionQuestion question) => _question = null;

    void ISessionListener.AgentPaused(SshAgentPause pause) { }

    void ISessionListener.AgentPauseEnded(SshAgentPause pause) { }

    void ISessionListener.UpdateReady() => _updates++;

    void ISessionListener.OutputHidden(HiddenOutput hidden) { }

    void ISessionListener.Copied(string text, ClipboardKind kind) => _copied.Add(text);

    [Fact]
    public async Task Output_shows_and_typing_reaches_the_host()
    {
        var (shell, _) = await Connect();

        shell.Send("hello");
        _session.Type("ls");
        _session.Press(new TerminalKeyPress(TerminalKey.Enter));

        ShowUntil("hello");
        await Wait.Until(() => shell.Input == "ls<Enter>");
    }

    [Fact]
    public async Task Typing_goes_before_output_that_waits()
    {
        using var hold = new ManualResetEventSlim();
        using var writing = new ManualResetEventSlim();
        _services.Terminals.Writing = _ =>
        {
            writing.Set();
            Assert.True(hold.Wait(TestSettings.Bound));
        };
        var (shell, emulator) = await Connect();
        shell.Send(new byte[256 * 1024]);
        Assert.True(writing.Wait(TestSettings.Bound, TestContext.Current.CancellationToken));

        _session.Type("stop");
        hold.Set();
        await Wait.Until(() => shell.Input == "stop");

        Assert.Equal(["write", "type stop"], emulator.Calls.Take(2));
    }

    /// <summary>The way out while a command prints without an end and no key stops it.</summary>
    [Fact]
    public async Task A_reset_goes_before_output_that_waits_and_sends_nothing()
    {
        using var hold = new ManualResetEventSlim();
        using var writing = new ManualResetEventSlim();
        _services.Terminals.Writing = _ =>
        {
            writing.Set();
            Assert.True(hold.Wait(TestSettings.Bound));
        };
        var (shell, emulator) = await Connect();
        shell.Send(new byte[256 * 1024]);
        Assert.True(writing.Wait(TestSettings.Bound, TestContext.Current.CancellationToken));

        _session.Reset();
        _session.Type("marker");
        hold.Set();
        await Wait.Until(() => shell.Input == "marker");

        Assert.Equal(["write", "reset, keeps text True", "type marker"], emulator.Calls.Take(3));
    }

    [Fact]
    public async Task Typing_and_a_new_size_go_between_the_parts_of_a_write_that_stops_early()
    {
        using var hold = new ManualResetEventSlim();
        using var writing = new ManualResetEventSlim();
        _services.Terminals.MostRead = 3;
        _services.Terminals.Writing = _ =>
        {
            writing.Set();
            Assert.True(hold.Wait(TestSettings.Bound));
        };
        var (shell, emulator) = await Connect();
        shell.Send("abcdefgh");
        Assert.True(writing.Wait(TestSettings.Bound, TestContext.Current.CancellationToken));

        _session.Type("stop");
        _session.Resize(new TerminalSize(90, 30), CellPixels.Standard);
        hold.Set();
        ShowUntil("abcdefgh");
        Assert.True(
            await _settling.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken)
        );
        _settled.Release();
        Assert.Equal(new TerminalSize(90, 30), shell.NextSize().Cells);

        Assert.Equal(
            ["write", "type stop", "write", "write", "resize 90x30"],
            emulator.Calls.Take(5)
        );
    }

    [Fact]
    public async Task Close_ends_a_write_that_stops_early_before_its_rest()
    {
        using var hold = new ManualResetEventSlim();
        using var writing = new ManualResetEventSlim();
        _services.Terminals.MostRead = 1;
        _services.Terminals.Writing = _ =>
        {
            writing.Set();
            Assert.True(hold.Wait(TestSettings.Bound));
        };
        var (shell, emulator) = await Connect();
        shell.Send(new byte[4096]);
        Assert.True(writing.Wait(TestSettings.Bound, TestContext.Current.CancellationToken));

        _session.Close();
        hold.Set();
        await emulator.Disposed.Task.Bounded();

        Assert.Equal(["write", "dispose"], emulator.Calls);
    }

    [Fact]
    public async Task The_end_shows_after_all_parts_of_the_last_output()
    {
        _services.Terminals.MostRead = 3;
        var (shell, emulator) = await Connect();

        shell.Send("goodbye");
        shell.End(new ProgramExit(0));
        RunUntilState<SessionEnded>();

        ShowUntil("goodbye" + Encoding.UTF8.GetString(TerminalResets.AtEnd));
        _session.Press(new TerminalKeyPress(TerminalKey.Enter));
        await _services.Ssh.NextConnection().Shell;
        ShowUntil(Encoding.UTF8.GetString(TerminalResets.BeforeConnecting));
        Assert.Equal(
            7 + TerminalResets.AtEnd.Length + TerminalResets.BeforeConnecting.Length,
            emulator.BytesWritten
        );
    }

    [Fact]
    public async Task A_flood_holds_a_bounded_amount_and_captures_only_frames_that_were_taken()
    {
        const int total = 4 * 1024 * 1024;
        FakeShell? flood = null;
        long most = 0;
        _services.Terminals.Writing = emulator =>
            most = Math.Max(most, (flood?.BytesRead ?? 0) - emulator.BytesWritten);
        var (shell, emulator) = await Connect();
        flood = shell;
        shell.Send(new byte[total]);

        await Wait.Until(() => emulator.BytesWritten == total);

        // One write past the bound, one read in progress.
        Assert.InRange(most, 1, SshAttempt.OutputBytes + 2 * 16 * 1024);
        Assert.InRange(emulator.Captures, 0, 1);
        shell.Send("end");
        ShowUntil("end");
        Assert.InRange(emulator.Captures, 2, 4);
    }

    [Fact]
    public async Task Titles_and_bells_are_announced_once_until_they_are_taken()
    {
        var (shell, emulator) = await Connect();
        var sent = 0;
        for (var i = 0; i < 1000; i++)
        {
            var output = $"title:{i};bell;";
            shell.Send(output);
            sent += output.Length;
        }
        await Wait.Until(() => emulator.BytesWritten == sent);
        // Alone, so the fake does not get it in two parts.
        shell.Send("title:last;");
        await Wait.Until(() => emulator.BytesWritten == sent + 11);
        while (_updates == 0)
        {
            _services.Ui.RunNext();
        }

        var update = _session.Take(shown: false);

        Assert.Equal(("last", true), (update.Title, update.Bell));
        Assert.Null(update.Frame);
        Assert.InRange(_updates, 1, 2);
        Assert.NotNull(_session.Take(shown: true).Frame);
    }

    /// <summary>Nothing can permit them yet. The output that asks for them shows as before.</summary>
    [Fact]
    public async Task A_copy_and_a_transfer_the_program_asks_for_have_no_effect()
    {
        var (shell, _) = await Connect();

        shell.Send("copy;transfer;end");
        ShowUntil("copy;transfer;end");

        Assert.Empty(_copied);
        Assert.Empty(shell.Input);
    }

    [Fact]
    public async Task A_host_that_does_not_read_holds_up_neither_output_nor_keys()
    {
        var (shell, emulator) = await Connect();
        shell.Reads = new TaskCompletionSource().Task;
        _session.Type("a");
        await shell.WriteStarted.Task.Bounded();

        shell.Send("still here");
        _session.Type("b");

        ShowUntil("still here");
        await Wait.Until(() => emulator.Calls.Contains("type b"));
        await CloseAndCheck(emulator);
        await shell.Disposed.Task.Bounded();
    }

    [Fact]
    public async Task A_burst_of_sizes_is_one_change_for_the_host()
    {
        var (shell, _) = await Connect();

        _session.Resize(new TerminalSize(90, 30), CellPixels.Standard);
        await _settling.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);
        _session.Resize(new TerminalSize(95, 31), CellPixels.Standard);
        _session.Resize(new TerminalSize(100, 32), CellPixels.Standard);
        _settled.Release();
        await _settling.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);
        _settled.Release();

        Assert.Equal(new TerminalSize(100, 32), shell.NextSize().Cells);
        _session.Resize(new TerminalSize(80, 24), CellPixels.Standard);
        _settled.Release();
        Assert.Equal(new TerminalSize(80, 24), shell.NextSize().Cells);
        Assert.Equal(0, shell.WaitingSizes);
    }

    [Fact]
    public async Task The_shell_starts_with_the_size_the_view_reported_during_the_login()
    {
        var login = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ssh.Login = (_, cancel) => login.Task.WaitAsync(cancel);
        _session.Start(ColorSchemes.All[0].Terminal);

        _session.Resize(new TerminalSize(120, 40), CellPixels.Standard);
        login.SetResult();

        var shell = await _services.Ssh.NextConnection().Shell;
        Assert.Equal(new TerminalSize(120, 40), shell.Size);
    }

    [Fact]
    public async Task An_exit_shows_after_the_last_output_and_Enter_connects_again()
    {
        var (shell, emulator) = await Connect();
        shell.Send("bye");
        shell.End(new ProgramExit(3));
        RunUntilState<SessionEnded>();

        Assert.Equal(new SessionEnded(new ProgramExit(3)), _states[^1]);
        ShowUntil("bye");
        _session.Type("lost");
        // The key that ended the program can still be down.
        var enter = new TerminalKeyPress(TerminalKey.Enter);
        _session.Press(enter with { Action = TerminalKeyAction.Repeat });
        _session.Press(enter with { Action = TerminalKeyAction.Release });
        emulator.Selected = "marker";
        _session.Copy(ClipboardKind.Clipboard);
        _services.Ui.RunUntil(() => _copied.Count > 0);
        Assert.Equal(new SessionEnded(new ProgramExit(3)), _states[^1]);
        _session.Press(enter);

        var again = await _services.Ssh.NextConnection().Shell;
        RunUntilState<SessionConnected>();
        again.Send("back");
        ShowUntil("back");
        Assert.DoesNotContain("type lost", emulator.Calls);
        Assert.Contains(_states, state => state is SessionConnecting);
    }

    [Fact]
    public async Task A_lost_connection_is_a_state_of_its_own()
    {
        var (shell, _) = await Connect();

        shell.Lose();

        RunUntilState<SessionLost>();
        await shell.Disposed.Task.Bounded();
    }

    [Fact]
    public void A_failed_login_keeps_the_reason_and_the_key()
    {
        _services.Ssh.Login = (_, _) =>
            throw new SshException(SshFailure.HostKeyChanged, "changed")
            {
                HostKey = FakeSsh.HostKey,
            };

        _session.Start(ColorSchemes.All[0].Terminal);
        RunUntilState<SessionFailed>();

        var failed = Assert.IsType<SessionFailed>(_states[^1]);
        Assert.Equal(SshFailure.HostKeyChanged, failed.Reason.Failure);
        Assert.Equal(FakeSsh.HostKey, failed.Reason.HostKey);
    }

    [Fact]
    public async Task A_question_waits_for_its_answer()
    {
        SecretText? password = null;
        _services.Ssh.Login = async (questions, cancel) =>
            password = await questions.PasswordAsync(2, cancel);
        _session.Start(ColorSchemes.All[0].Terminal);
        _services.Ui.RunUntil(() => _question is not null);

        var question = Assert.IsType<PasswordQuestion>(_question);
        using var answer = new SecretText("secret");
        question.Answer(answer);
        await _services.Ssh.NextConnection().Shell;

        Assert.Equal(2, question.Attempt);
        Assert.Same(answer, password);
        _services.Ui.RunUntil(() => _question is null);
    }

    /// <summary>The user can answer while the attempt ends for another reason.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_nobody_takes_is_cleared(bool answeredFirst)
    {
        var question = new PasswordQuestion(1);
        using var answer = new SecretText("secret");

        if (answeredFirst)
        {
            question.Answer(answer);
        }
        await question.AbandonAsync();
        if (!answeredFirst)
        {
            question.Answer(answer);
        }

        Assert.Throws<ObjectDisposedException>(() => answer.Span.Length);
    }

    [Fact]
    public async Task Canceling_abandons_an_open_question()
    {
        _services.Ssh.Login = async (questions, cancel) =>
            (await questions.PasswordAsync(1, cancel))?.Dispose();
        _session.Start(ColorSchemes.All[0].Terminal);
        _services.Ui.RunUntil(() => _question is not null);
        var question = Assert.IsType<PasswordQuestion>(_question);
        using var answer = new SecretText("secret");

        _session.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => question.Answered.Bounded());
        question.Answer(answer);

        Assert.Throws<ObjectDisposedException>(() => answer.Span.Length);
    }

    [Fact]
    public async Task An_empty_request_of_the_host_is_answered_without_a_question()
    {
        IReadOnlyList<SecretText>? answers = null;
        _services.Ssh.Login = async (questions, cancel) =>
            answers = await questions.AnswerAsync(new SshInteractiveRequest("", "\n", []), cancel);

        await Connect();

        Assert.Empty(answers!);
        Assert.Null(_question);
    }

    [Fact]
    public async Task Cancel_ends_an_open_question_and_the_attempt()
    {
        _services.Ssh.Login = async (questions, cancel) =>
            await questions.TrustHostAsync(FakeSsh.HostKey, hasAuthority: false, cancel);
        _session.Start(ColorSchemes.All[0].Terminal);
        _services.Ui.RunUntil(() => _question is not null);

        _session.Cancel();

        RunUntilState<SessionCanceled>();
        Assert.Null(_question);
#pragma warning disable CA2000 // The session disposes the emulator.
        await CloseAndCheck(_services.Terminals.Next());
#pragma warning restore CA2000
    }

    [Fact]
    public async Task Close_during_a_login_ends_it_and_disposes_the_emulator()
    {
        _services.Ssh.Login = (_, cancel) => Task.Delay(Timeout.Infinite, cancel);
        _session.Start(ColorSchemes.All[0].Terminal);

#pragma warning disable CA2000 // The session disposes the emulator.
        await CloseAndCheck(_services.Terminals.Next());
#pragma warning restore CA2000
    }

    [Fact]
    public async Task Close_disposes_the_shell_then_the_connection()
    {
        _session.Start(ColorSchemes.All[0].Terminal);
        var connection = _services.Ssh.NextConnection();
        var shell = await connection.Shell;

        _session.Close();

        await connection.Disposed.Task.Bounded();
        Assert.True(shell.Disposed.Task.IsCompleted);
    }

    [Fact]
    public async Task An_emulator_that_fails_ends_the_connection()
    {
        var (shell, emulator) = await Connect();

        shell.Send("break;");

        RunUntilState<SessionBroken>();
        await emulator.Disposed.Task.Bounded();
        await shell.Disposed.Task.Bounded();

        _session.Type("lost");
        _session.Paste("lost");
        Assert.Equal(0, _session.Waiting);
    }

    [Theory]
    [InlineData(true, false, "mouse WheelUp")]
    [InlineData(false, false, "mouse WheelUp,scroll 3")]
    [InlineData(true, true, "scroll 3")]
    public async Task A_wheel_step_scrolls_unless_the_program_takes_it(
        bool takes,
        bool scroll,
        string expected
    )
    {
        var (_, emulator) = await Connect();
        emulator.TakesWheel = takes;

        _session.Wheel(new TerminalMouse(MouseAction.WheelUp, MouseButton.None, 0, 0), scroll);
        _session.Type("end");
        await Wait.Until(() => emulator.Calls.Contains("type end"));

        Assert.Equal(expected.Split(','), emulator.Calls.SkipLast(1));
    }

    [Fact]
    public async Task Copy_hands_over_the_selection_and_nothing_without_one()
    {
        var (_, emulator) = await Connect();

        _session.Copy(ClipboardKind.Clipboard);
        _session.Type("then");
        await Wait.Until(() => emulator.Calls.Contains("type then"));
        emulator.Selected = "text";
        _session.Copy(ClipboardKind.Clipboard);
        _services.Ui.RunUntil(() => _copied.Count > 0);

        Assert.Equal(["text"], _copied);
    }

    /// <summary>A long selection must not hold up the end of the program.</summary>
    [Fact]
    public async Task The_end_of_the_workers_cancels_a_copy()
    {
        var (_, emulator) = await Connect();
        emulator.HoldsCopy = true;

        _session.Copy(ClipboardKind.Clipboard);
        await Wait.Until(() => emulator.Calls.Contains("copying"));

        Assert.Empty(await _services.App.Workers.CloseAsync(TestSettings.Bound / 2));
        Assert.Empty(_copied);
    }

    private async Task<(FakeShell Shell, FakeEmulator Emulator)> Connect()
    {
        Assert.True(_session.Start(ColorSchemes.All[0].Terminal));
        var shell = await _services.Ssh.NextConnection().Shell;
        RunUntilState<SessionConnected>();
        return (shell, _services.Terminals.Next());
    }

    private void RunUntilState<T>() =>
        _services.Ui.RunUntil(() => _states.Count > 0 && _states[^1] is T);

    /// <summary>Takes frames, as the view does, until one shows a text.</summary>
    private void ShowUntil(string text)
    {
        while (
            _session.Take(shown: true).Frame is not { } frame
            || !frame.Row(0)[0].Text!.Contains(text, StringComparison.Ordinal)
        )
        {
            _services.Ui.RunNext();
        }
    }

    private async Task CloseAndCheck(FakeEmulator emulator)
    {
        _session.Close();
        await emulator.Disposed.Task.Bounded();
    }
}
