using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Session;

/// <summary>Screen updates the program marks: <c>begin;</c> and <c>end;</c> in the fake.</summary>
public sealed class UpdateHoldTests : IDisposable, ISessionListener
{
    private static readonly TimeSpan _step = UpdateHold.Longest / 3;

    private readonly Services _services = new();
    private readonly ManualClock _clock = new();
    private readonly List<string> _shown = [];
    private readonly TerminalSession _session;
    private SessionState? _state;

    public UpdateHoldTests() =>
        _session = new TerminalSession(
            _services.App,
            new Destination("host", "me"),
            this,
            new FakePictures(),
            _ => Task.CompletedTask,
            _clock
        );

    public void Dispose() => _services.Dispose();

    void ISessionListener.BannerChanged(IReadOnlyList<HostBanner> banners) { }

    void ISessionListener.StateChanged(SessionState state) => _state = state;

    void ISessionListener.Resolved(HostPlan plan) { }

    void ISessionListener.Noted(Action<LoginNotices> add) { }

    void ISessionListener.Asked(SessionQuestion question) { }

    void ISessionListener.Settled(SessionQuestion question) { }

    void ISessionListener.AgentPaused(SshAgentPause pause) { }

    void ISessionListener.AgentPauseEnded(SshAgentPause pause) { }

    void ISessionListener.UpdateReady()
    {
        if (_session.Take(shown: true).Frame is { } frame)
        {
            _shown.Add(frame.Row(0)[0].Text!);
        }
    }

    void ISessionListener.OutputHidden(HiddenOutput hidden) { }

    void ISessionListener.Copied(string text, ClipboardKind kind) { }

    [Fact]
    public async Task No_frame_shows_half_an_update_and_the_rest_goes_on_meanwhile()
    {
        var (shell, emulator) = await Begin();

        _session.Type("key");
        _session.ScrollTo(5);
        _session.StartSelection(1, 2, SelectionUnit.Word);
        _session.Resize(new TerminalSize(90, 30), CellPixels.Standard);
        Assert.Equal(new TerminalSize(90, 30), (await Task.Run(shell.NextSize)).Cells);
        Assert.Equal("key", shell.Input);
        Assert.Contains("scroll 5", emulator.Calls);
        Assert.Contains("select 1,2 Word", emulator.Calls);
        shell.Send("end;");
        _services.Ui.RunUntil(() => _shown.Contains("begin;end;"));

        Assert.DoesNotContain("begin;", _shown);
        Assert.DoesNotContain("end update", emulator.Calls);
    }

    [Fact]
    public async Task An_update_the_program_does_not_finish_shows_after_the_bound()
    {
        var (shell, emulator) = await Begin();
        _clock.Advance(UpdateHold.Longest - TimeSpan.FromTicks(1));
        // The key wakes the worker, and the second one shows that it went on without a frame.
        _session.Type("a");
        await Until(() => shell.Input == "a");
        _session.Type("b");
        await Until(() => shell.Input == "ab");
        Assert.DoesNotContain("begin;", _shown);
        Assert.DoesNotContain("end update", emulator.Calls);

        _clock.Advance(TimeSpan.FromTicks(1));

        _services.Ui.RunUntil(() => _shown.Contains("begin;"));
        Assert.Single(emulator.Calls, "end update");
    }

    [Fact]
    public async Task Updates_back_to_back_hold_the_screen_no_longer_than_one()
    {
        var (shell, emulator) = await Begin();
        for (var i = 0; i < 2; i++)
        {
            _clock.Advance(_step);
            var before = emulator.BytesWritten;
            shell.Send("end;begin;");
            await Until(() => emulator.BytesWritten == before + 10);
        }
        Assert.DoesNotContain(_shown, text => text.Contains("begin", StringComparison.Ordinal));

        _clock.Advance(_step);

        _services.Ui.RunUntil(() => _shown.Contains("begin;end;begin;end;begin;"));
    }

    [Fact]
    public async Task The_end_of_the_connection_ends_the_update()
    {
        var (shell, _) = await Begin();

        shell.End(null);

        _services.Ui.RunUntil(() => _state is SessionEnded && _shown[^1].Contains("begin;"));
    }

    /// <summary>Connects and leaves an update open, with its time running.</summary>
    private async Task<(FakeShell Shell, FakeEmulator Emulator)> Begin()
    {
        Assert.True(_session.Start(ColorSchemes.All[0].Terminal));
        var shell = await _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => _state is SessionConnected);
        shell.Send("begin;");
        await Until(() => _clock.Waiting == 1);
        return (shell, _services.Terminals.Next());
    }

    /// <summary>Runs what is posted until a condition holds, which may come without a post.</summary>
    private Task Until(Func<bool> condition) =>
        Wait.Until(() =>
        {
            while (!condition())
            {
                if (!_services.Ui.TryRunNext())
                {
                    return false;
                }
            }
            return true;
        });
}
