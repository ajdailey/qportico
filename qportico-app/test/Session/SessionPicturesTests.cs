using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Session;

/// <summary>Pictures in the frames of a session; the test is the UI thread.</summary>
public sealed class SessionPicturesTests : IDisposable, ISessionListener
{
    private readonly Services _services = new();
    private readonly FakePictures _pictures = new();
    private readonly FakePicture _picture = new(10, 20, CellPixels.Standard);
    private readonly TerminalSession _session;
    private readonly List<HiddenOutput> _hidden = [];
    private readonly ManualClock _clock = new();
    private SessionState _state = new SessionConnecting();
    private TerminalFrame? _frame;
    private bool _isShown = true;

    public SessionPicturesTests() =>
        _session = new TerminalSession(
            _services.App,
            new Destination("host", "me"),
            this,
            _pictures,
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

    void ISessionListener.UpdateReady() => _frame = _session.Take(_isShown).Frame ?? _frame;

    void ISessionListener.OutputHidden(HiddenOutput hidden) => _hidden.Add(hidden);

    void ISessionListener.Copied(string text, ClipboardKind kind) { }

    [Fact]
    public async Task The_pictures_of_a_frame_are_ready_before_the_UI_thread_gets_it()
    {
        await ConnectWithPicture();

        Assert.Same(_picture, Assert.Single(_frame!.Pictures).Picture);
        Assert.Contains(_frame, _pictures.Prepared);
    }

    [Fact]
    public async Task A_hidden_terminal_holds_no_picture_and_gets_them_back_when_it_shows()
    {
        var (shell, emulator) = await ConnectWithPicture();
        shell.Send("waits");
        await Wait.Until(() => _pictures.Prepared.Last().Row(0)[0].Text == "xwaits");

        SetShown(false);
        shell.Send(" more");
        _session.Type("key");
        await Wait.Until(() => shell.Input == "key");

        // The one that waited was not taken; it and a later one keep the place and not the picture.
        var before = _pictures.Prepared.Count;
        var waiting = _session.Take(shown: true).Frame!;
        Assert.Null(Assert.Single(waiting.Pictures).Picture);
        await Wait.Until(() => _pictures.Prepared.Count > before);
        Assert.All(_pictures.Prepared.Skip(before), frame =>
            Assert.All(frame.Pictures, place => Assert.Null(place.Picture))
        );
        Assert.Same(_picture, emulator.Pictures[0].Picture);

        SetShown(true);
        ((ISessionListener)this).UpdateReady();
        _services.Ui.RunUntil(() =>
            _frame!.Pictures[0].Picture == _picture && _frame.Row(0)[0].Text == "xwaits more"
        );
    }

    /// <summary>Nothing takes messages after the worker, so the caller has to do it.</summary>
    [Fact]
    public async Task A_broken_session_gives_the_picture_that_waits_back_when_it_is_hidden()
    {
        var (shell, _) = await ConnectWithPicture();
        _isShown = false;
        shell.Send("y");
        await Wait.Until(() => _pictures.Prepared.Last().Row(0)[0].Text == "xy");
        shell.Send("break;");
        _services.Ui.RunUntil(() => _state is SessionBroken);

        _session.SetShown(false);

        Assert.Null(Assert.Single(_session.Take(shown: true).Frame!.Pictures).Picture);
    }

    [Fact]
    public async Task A_picture_that_cannot_be_drawn_leaves_the_session_alive_and_is_logged_once()
    {
        _pictures.Fails = true;
        var (shell, _) = await ConnectWithPicture();

        shell.Send("y");
        _services.Ui.RunUntil(() => _frame?.Row(0)[0].Text == "xy");

        Assert.IsType<SessionConnected>(_state);
        var line = Assert.Single(_services.App.Recent.Snapshot(), line =>
            line.Contains("cannot be drawn")
        );
        Assert.DoesNotContain("no picture", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("picture;", HiddenOutput.Picture)]
    [InlineData("string;", HiddenOutput.Text)]
    public async Task Output_that_does_not_show_is_told_after_the_delay(
        string start,
        object expected
    )
    {
        var (shell, _) = await Connect();
        shell.Send(start + "x");
        await Until(() => _clock.Waiting == 1);
        _clock.Advance(HiddenOutputWatch.Delay - TimeSpan.FromTicks(1));
        shell.Send("y");
        ShowUntil(start + "xy");
        Assert.Empty(_hidden);

        _clock.Advance(TimeSpan.FromTicks(1));
        _services.Ui.RunUntil(() => _hidden.Count > 0);
        Assert.Equal((HiddenOutput)expected, Assert.Single(_hidden));

        _session.ShowOutput();
        _services.Ui.RunUntil(() => _hidden.Count > 1);
        Assert.Equal(HiddenOutput.None, _hidden[1]);
    }

    /// <summary>An animation: a new picture begins in the output that ends the one before.</summary>
    [Fact]
    public async Task Pictures_that_follow_each_other_are_not_told()
    {
        var (shell, _) = await Connect();
        var text = "picture;x";
        shell.Send(text);
        await Until(() => _clock.Waiting == 1);
        for (var i = 0; i < 3; i++)
        {
            _clock.Advance(HiddenOutputWatch.Delay / 2);
            shell.Send("shown;picture;xyz");
            text += "shown;picture;xyz";
            ShowUntil(text);
        }

        // A later one that stays is told, so the ones before would have been.
        await Until(() => _clock.Waiting == 1);
        Assert.Empty(_hidden);
        _clock.Advance(HiddenOutputWatch.Delay);
        _services.Ui.RunUntil(() => _hidden.Count > 0);
    }

    private void SetShown(bool shown)
    {
        _isShown = shown;
        _session.SetShown(shown);
    }

    private void ShowUntil(string text) =>
        _services.Ui.RunUntil(() => _frame?.Row(0)[0].Text == text);

    private async Task<(FakeShell Shell, FakeEmulator Emulator)> ConnectWithPicture()
    {
        var (shell, emulator) = await Connect();
        emulator.Pictures = [new PicturePlace(_picture, 0, 0, 1, 1, 0, 0)];
        shell.Send("x");
        ShowUntil("x");
        return (shell, emulator);
    }

    private async Task<(FakeShell Shell, FakeEmulator Emulator)> Connect()
    {
        Assert.True(_session.Start(ColorSchemes.All[0].Terminal));
        var shell = await _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => _state is SessionConnected);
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
