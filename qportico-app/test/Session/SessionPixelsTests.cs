using System.Text;
using QPortico.App.Connection;
using QPortico.App.Session;
using QPortico.App.Theme;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Core.Terminal;

namespace QPortico.App.Tests.Session;

/// <summary>The size of a cell and the setting for pictures, on their way to emulator and host.</summary>
public sealed class SessionPixelsTests : IDisposable, ISessionListener
{
    private static readonly TerminalSize _size = SessionSize.First.Cells;

    private readonly Services _services = new();
    private TerminalSession? _session;
    private SessionState _state = new SessionConnecting();

    private TerminalSession Session =>
        _session ??= new TerminalSession(
            _services.App,
            new Destination("host", "me"),
            this,
            new FakePictures(),
            _ => Task.CompletedTask
        );

    /// <summary>The session's emulator, once it is started.</summary>
    private FakeEmulator Emulator => field ??= _services.Terminals.Next();

    public void Dispose() => _services.Dispose();

    void ISessionListener.BannerChanged(IReadOnlyList<HostBanner> banners) { }

    void ISessionListener.StateChanged(SessionState state) => _state = state;

    void ISessionListener.Resolved(HostPlan plan) { }

    void ISessionListener.Noted(Action<LoginNotices> add) { }

    void ISessionListener.Asked(SessionQuestion question) { }

    void ISessionListener.Settled(SessionQuestion question) { }

    void ISessionListener.AgentPaused(SshAgentPause pause) { }

    void ISessionListener.AgentPauseEnded(SshAgentPause pause) { }

    void ISessionListener.UpdateReady() { }

    void ISessionListener.OutputHidden(HiddenOutput hidden) { }

    void ISessionListener.Copied(string text, ClipboardKind kind) { }

    [Fact]
    public async Task Emulator_and_host_get_the_standard_cell_before_the_view_reports_one()
    {
        var (shell, emulator) = await Connect();

        Assert.Equal((_size, CellPixels.Standard), (shell.Size, shell.Cell));
        Assert.Equal((CellPixels.Standard, true), (emulator.Cell, emulator.ShowsPictures));
    }

    [Fact]
    public async Task The_shell_starts_with_the_cell_the_view_reported_during_the_login()
    {
        var login = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ssh.Login = (_, cancel) => login.Task.WaitAsync(cancel);
        Assert.True(Session.Start(ColorSchemes.All[0].Terminal));

        Session.Resize(_size, new CellPixels(9, 18));
        await Wait.Until(() => Emulator.Cell == new CellPixels(9, 18));
        login.SetResult();

        var shell = await _services.Ssh.NextConnection().Shell;
        Assert.Equal((_size, new CellPixels(9, 18)), (shell.Size, shell.Cell));
        Assert.DoesNotContain(Emulator.Calls, call =>
            call.StartsWith("resize", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task A_new_cell_while_the_shell_starts_reaches_the_host()
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Ssh.ShellStart = start.Task;
        Assert.True(Session.Start(ColorSchemes.All[0].Terminal));
        var shell = await _services.Ssh.NextConnection().Shell;
        Assert.Equal(CellPixels.Standard, shell.Cell);

        Session.Resize(_size, new CellPixels(9, 18));
        await Wait.Until(() => Emulator.Cell == new CellPixels(9, 18));
        start.SetResult();

        Assert.Equal((_size, new CellPixels(9, 18)), shell.NextSize());
    }

    /// <summary>A display with another scale can keep the number of cells.</summary>
    [Theory]
    [InlineData(18, 36, 18, 36)]
    [InlineData(0, 0, 4, 4)]
    [InlineData(int.MinValue, int.MaxValue, 4, 256)]
    public async Task A_new_cell_alone_reaches_both_within_its_limits(
        int width,
        int height,
        int limitedWidth,
        int limitedHeight
    )
    {
        var (shell, emulator) = await Connect();
        var expected = new CellPixels(limitedWidth, limitedHeight);

        Session.Resize(_size, new CellPixels(width, height));

        Assert.Equal((_size, expected), shell.NextSize());
        Assert.Equal(expected, emulator.Cell);
        Session.Resize(_size, expected);
        Session.Resize(new TerminalSize(90, 30), expected);
        Assert.Equal((new TerminalSize(90, 30), expected), shell.NextSize());
        Assert.Equal(0, shell.WaitingSizes);
    }

    [Fact]
    public async Task Without_pictures_the_host_does_not_learn_the_size_of_a_cell()
    {
        Assert.True(await _services.App.Settings.UpdateAsync(old => old with { Pictures = false }));
        var (shell, emulator) = await Connect();
        Assert.Equal((_size, default), (shell.Size, shell.Cell));
        Assert.False(emulator.ShowsPictures);

        // The cell alone is nothing new for the host.
        Session.Resize(_size, new CellPixels(9, 18));
        // The session joins sizes that wait, so the first one has to be taken.
        await Wait.Until(() => emulator.Cell == new CellPixels(9, 18));
        Session.Resize(new TerminalSize(90, 30), new CellPixels(9, 18));
        Assert.Equal((new TerminalSize(90, 30), default), shell.NextSize());
        Assert.Equal(new CellPixels(9, 18), emulator.Cell);

        Session.SetPictures(true);
        Assert.Equal((new TerminalSize(90, 30), new CellPixels(9, 18)), shell.NextSize());
        Assert.True(emulator.ShowsPictures);

        Session.SetPictures(false);
        Assert.Equal((new TerminalSize(90, 30), default), shell.NextSize());
        Assert.False(emulator.ShowsPictures);
    }

    /// <summary>A program that was cut off can leave the modes that place a picture.</summary>
    [Fact]
    public void Connecting_again_resets_the_modes_of_pictures()
    {
        var resets = Encoding.ASCII.GetString(TerminalResets.BeforeConnecting);

        Assert.Contains("\e[?80l", resets);
        Assert.Contains("\e[?8452l", resets);
    }

    private async Task<(FakeShell Shell, FakeEmulator Emulator)> Connect()
    {
        Assert.True(Session.Start(ColorSchemes.All[0].Terminal));
        var shell = await _services.Ssh.NextConnection().Shell;
        _services.Ui.RunUntil(() => _state is SessionConnected);
        return (shell, Emulator);
    }
}
