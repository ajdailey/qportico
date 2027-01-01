using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using QPortico.App.About;
using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.App.View;

namespace QPortico.Ui.Tests;

/// <summary>A clipboard that fails, and handlers that throw.</summary>
public sealed class DesktopTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    private string? Notice => Window.FindControl<TextBlock>("NoticeText")!.Text;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_copy_that_fails_tells_the_user_and_the_log(bool missing)
    {
        var (_, emulator) = await _fixture.Open();
        emulator.Selected = "text";
        Break(missing);

        _fixture.Choose(CommandId.Copy);

        await Wait.Until(() => Notice == Messages.Get(UiText.NoticeNotCopied));
        Assert.Contains("The UI task copy failed", Assert.Single(_fixture.Log), Ordinal);
    }

    [AvaloniaFact]
    public async Task The_copy_buttons_of_the_dialogs_tell_the_user_too()
    {
        Break();
        Window.ShowText("title", "text", atEnd: false);
        var text = Assert.IsType<TextWindow>(Assert.Single(Window.OwnedWindows));

        WindowFixture.Click(text.FindControl<Button>("CopyButton")!);

        await Wait.Until(() => Notice == Messages.Get(UiText.NoticeNotCopied));
        text.Close();
        Window.ShowNotice("");
        _fixture.Choose(CommandId.About);
        await Wait.Until(() => Window.OwnedWindows.Count == 1);
        var about = Assert.IsType<AboutDialog>(Window.OwnedWindows[0]);

        WindowFixture.Click(about.FindControl<Button>("CopyButton")!);

        await Wait.Until(() => Notice == Messages.Get(UiText.NoticeNotCopied));
        about.Close();
    }

    /// <summary>The headless platform opens no page.</summary>
    [AvaloniaFact]
    public async Task A_link_in_About_that_opens_nothing_tells_the_user()
    {
        _fixture.Choose(CommandId.About);
        await Wait.Until(() => Window.OwnedWindows.Count == 1);
        var about = Assert.IsType<AboutDialog>(Window.OwnedWindows[0]);

        WindowFixture.Click(about.FindControl<Button>("ProjectLink")!);

        await Wait.Until(() =>
            Notice == Messages.Format(UiText.NoticeNotOpened, AboutInfo.ProjectPage)
        );
        about.Close();
    }

    [AvaloniaFact]
    public async Task An_exception_while_pasting_is_logged_without_its_message()
    {
        Break();
        Window.ReadClipboard(_ => { });
        await Wait.Until(() => _fixture.Log.Count == 1);

        Window.Desktop.Clipboards = _ => Window.Clipboard;
        await Window.Clipboard!.SetTextAsync("text");
        Window.ReadClipboard(_ => throw new FormatException("flagword"));

        await Wait.Until(() => _fixture.Log.Count == 2);
        Assert.Contains("System.FormatException", _fixture.Log[1], Ordinal);
        Assert.DoesNotContain("flagword", _fixture.Log[1], Ordinal);
    }

    [AvaloniaFact]
    public void A_missing_primary_selection_is_no_failure()
    {
        Break(missing: true);

        Window.CopyText("text", () => Assert.Fail("reported"), ClipboardKind.Primary);

        Assert.Empty(_fixture.Log);
    }

    private const StringComparison Ordinal = StringComparison.Ordinal;

    private void Break(bool missing = false) =>
        Window.Desktop.Clipboards = _ =>
            missing ? null : throw new InvalidOperationException("mock clipboard");
}
