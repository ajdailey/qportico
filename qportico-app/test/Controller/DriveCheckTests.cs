using QPortico.App.Controller;
using QPortico.App.I18n;
using QPortico.Core.Util.Os;

namespace QPortico.App.Tests.Controller;

public sealed class DriveCheckTests
{
    [Fact]
    public void A_drive_without_access_rights_gives_one_notice_and_one_warning()
    {
        using var services = new Services(new OpenDrives(_ => true));
        var view = new FakeMainView();

        _ = new MainController(view, services.App);
        // The warning's marker and the notice.
        services.Ui.RunNext();
        services.Ui.RunNext();

        var ssh = Path.Combine(services.Home, ".ssh");
        Assert.Equal(
            Messages.Format(UiText.NoticeNoAccessRights, $"{services.Settings}, {ssh}"),
            view.Notice
        );
        Assert.True(view.WarningMarker);
        Assert.Contains(ssh, Assert.Single(services.App.Recent.Snapshot()), Ordinal);
    }

    [Fact]
    public async Task Only_the_folders_on_such_a_drive_are_named()
    {
        using var services = new Services(
            new OpenDrives(folder => folder.EndsWith(".ssh", Ordinal))
        );

        _ = new MainController(new FakeMainView(), services.App);
        Assert.Empty(await services.App.Workers.CloseAsync(TestSettings.Bound));

        var line = Assert.Single(services.App.Recent.Snapshot());
        Assert.DoesNotContain(services.Settings, line, Ordinal);
    }

    [Fact]
    public async Task Other_drives_give_no_notice()
    {
        using var services = new Services(new OpenDrives(_ => false));

        _ = new MainController(new FakeMainView(), services.App);
        Assert.Empty(await services.App.Workers.CloseAsync(TestSettings.Bound));

        Assert.Empty(services.App.Recent.Snapshot());
        Assert.False(services.Ui.TryRunNext());
    }

    private const StringComparison Ordinal = StringComparison.Ordinal;

    /// <param name="isOpen">Tells whether a folder is on a drive without access rights.</param>
    private sealed class OpenDrives(Func<string, bool> isOpen) : UnixTraits
    {
        public override IReadOnlyList<string> TerminalFonts => [];

        public override string UserSettings(Func<string, string?> environment, string home) => home;

        public override bool StoresAccess(string folder) => !isOpen(folder);
    }
}
