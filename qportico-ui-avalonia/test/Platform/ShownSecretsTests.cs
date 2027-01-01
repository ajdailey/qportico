using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;
using QPortico.Ui.Tests.Secrets;

namespace QPortico.Ui.Tests.Platform;

/// <summary>A window whose password shows: its previews show the icon, whatever the setting says.</summary>
[Collection(nameof(WholeProgram))]
public sealed class ShownSecretsTests : IDisposable
{
    private readonly FakePicture _picture = new();
    private readonly ListLog _log = new();
    private readonly SecretFieldFixture _fixture;

    public ShownSecretsTests()
    {
        MinimizedPicture.Use(_picture, _log);
        _fixture = new SecretFieldFixture();
        _fixture.Type("mock");
        Dispatcher.UIThread.RunJobs();
        Assert.True(Window.IsActive);
        Assert.Empty(_picture.On);
    }

    private Window Window => _fixture.Window;

    private SecretField Field => _fixture.Field;

    public void Dispose()
    {
        _fixture.Dispose();
        MinimizedPicture.IsOn = false;
        MinimizedPicture.Use(null, NullLogger.Instance);
    }

    /// <summary>Inside the change of the property: the toolkit has not drawn a character yet.</summary>
    [AvaloniaFact]
    public void The_icon_is_there_before_the_characters_are_drawn()
    {
        Field.IsShown = true;

        Assert.Equal([Window], _picture.On);
    }

    [AvaloniaFact]
    public void The_content_returns_once_the_window_is_drawn_without_the_password()
    {
        Field.IsShown = true;

        Field.IsShown = false;
        Assert.Equal([Window], _picture.On);
        CompleteDraw();

        Assert.Empty(_picture.On);
    }

    /// <summary>What is drawn then has the password again.</summary>
    [AvaloniaFact]
    public void A_password_that_shows_again_meanwhile_keeps_the_icon()
    {
        Field.IsShown = true;
        Field.IsShown = false;
        Field.IsShown = true;

        CompleteDraw();

        Assert.Equal([Window], _picture.On);
    }

    /// <summary>The first drawing can be from before the second password was hidden.</summary>
    [AvaloniaFact]
    public void Only_the_last_drawing_counts()
    {
        Field.IsShown = true;
        Field.IsShown = false;
        var first = _picture.Draws[^1].Drawn;
        Field.IsShown = true;
        Field.IsShown = false;

        first.SetResult();
        Assert.Equal([Window], _picture.On);
        CompleteDraw();

        Assert.Empty(_picture.On);
    }

    [AvaloniaFact]
    public void Each_field_of_the_window_counts()
    {
        _fixture.Other.IsShown = true;
        Field.IsShown = true;

        Field.IsShown = false;
        Assert.Empty(_picture.Draws);
        _fixture.Other.IsShown = false;
        CompleteDraw();

        Assert.Empty(_picture.On);
    }

    /// <summary>Through any way: the button, the taskbar, the keyboard and Show Desktop.</summary>
    [AvaloniaFact]
    public void A_minimized_window_hides_it_and_keeps_the_icon_until_it_is_back()
    {
        Field.IsShown = true;

        Window.WindowState = WindowState.Minimized;
        Assert.False(Field.IsShown);
        Assert.Empty(_picture.Draws);
        Assert.Equal([Window], _picture.On);
        Window.WindowState = WindowState.Normal;
        CompleteDraw();

        Assert.Empty(_picture.On);
        // What was typed stays.
        using var typed = Field.Take();
        Assert.Equal("mock", typed.Span.ToString());
    }

    [AvaloniaFact]
    public void A_window_that_is_minimized_while_it_is_drawn_keeps_the_icon()
    {
        Field.IsShown = true;
        Field.IsShown = false;

        Window.WindowState = WindowState.Minimized;
        CompleteDraw();

        Assert.Equal([Window], _picture.On);
    }

    /// <summary>The last picture of the window itself then has no password either.</summary>
    [AvaloniaFact]
    public void The_message_before_the_minimizing_hides_every_password()
    {
        Field.IsShown = true;
        _fixture.Other.IsShown = true;

        _picture.Minimizes[Window]();

        Assert.False(Field.IsShown);
        Assert.False(_fixture.Other.IsShown);
    }

    /// <summary>Show Desktop leaves a window with a dialog as it is, only not active.</summary>
    [AvaloniaFact]
    public void While_the_desktop_is_shown_the_icon_stays()
    {
        Field.IsShown = true;
        SetActive(false);

        Field.IsShown = false;
        Assert.Empty(_picture.Draws);
        SetActive(true);
        CompleteDraw();

        Assert.Empty(_picture.On);
    }

    [AvaloniaFact]
    public void A_window_behind_its_own_dialog_is_on_the_screen()
    {
        Field.IsShown = true;
        var dialog = new Window();
        _ = dialog.ShowDialog(Window);
        Dispatcher.UIThread.RunJobs();
        SetActive(false);
        Assert.True(dialog.IsActive);

        Field.IsShown = false;
        CompleteDraw();

        Assert.Empty(_picture.On);
        dialog.Close();
    }

    [AvaloniaFact]
    public void A_field_that_leaves_the_window_ends_it()
    {
        Field.IsShown = true;

        _fixture.Panel.Children.Remove(Field);
        CompleteDraw();

        Assert.False(Field.IsShown);
        Assert.Empty(_picture.On);
    }

    /// <summary>It can be set before the field has a window, and before the window shows.</summary>
    [AvaloniaFact]
    public void A_field_that_shows_already_counts_in_a_new_window()
    {
        var field = new SecretField { IsShown = true };
        var window = new Window { Content = field };

        window.Show();

        Assert.Contains(window, _picture.On);
        window.Close();
        Assert.False(ShownSecrets.Has(window));
    }

    /// <summary>The window is not known before the second try.</summary>
    [AvaloniaFact]
    public void A_password_that_shows_before_the_second_try_counts()
    {
        _picture.Failures = 1;
        var field = new SecretField();
        var window = new Window { Content = field };
        window.Opened += (_, _) => field.IsShown = true;

        window.Show();
        field.IsShown = true;

        Assert.Contains(window, _picture.On);
        window.Close();
    }

    [AvaloniaFact]
    public void Another_window_keeps_its_content()
    {
        var other = new Window();
        other.Show();

        Field.IsShown = true;

        Assert.Equal([Window], _picture.On);
        other.Close();
    }

    [AvaloniaFact]
    public void The_setting_does_not_end_it()
    {
        MinimizedPicture.IsOn = true;
        Field.IsShown = true;

        MinimizedPicture.IsOn = false;
        Assert.Equal([Window], _picture.On);
        MinimizedPicture.IsOn = true;
        Field.IsShown = false;
        CompleteDraw();

        Assert.Equal([Window], _picture.On);
    }

    [AvaloniaFact]
    public void A_drawing_that_fails_keeps_the_icon_and_is_logged()
    {
        Field.IsShown = true;
        Field.IsShown = false;

        _picture.Draws[^1].Drawn.SetException(new InvalidOperationException("flagword"));

        Assert.Equal([Window], _picture.On);
        Assert.DoesNotContain("flagword", Assert.Single(_log.Lines), StringComparison.Ordinal);
    }

    /// <summary>The system can refuse once; the next change tries again.</summary>
    [AvaloniaFact]
    public void A_refused_switch_is_tried_again()
    {
        _picture.Failures = 1;
        Field.IsShown = true;
        Assert.Empty(_picture.On);

        _fixture.Other.IsShown = true;

        Assert.Equal([Window], _picture.On);
        Assert.Single(_log.Lines);
    }

    /// <summary>In every tab: one that is not selected shows again after a change of the tab.</summary>
    [AvaloniaFact]
    public async Task A_password_in_any_tab_of_the_main_window_counts()
    {
        using var fixture = new WindowFixture();
        await fixture.Open();
        fixture.Session.Ask(
            new QuestionForm("Mock", UiText.ButtonConnect, UiText.ButtonCancel)
            {
                Fields = [new("_Password:", true)],
            },
            _ => { }
        );
        fixture.Window.UpdateLayout();
        var field = Assert.IsType<SecretField>(fixture.Session.Question!.Fields[0].Box);
        field.IsShown = true;
        await fixture.Open("lake");
        Assert.Contains(fixture.Window, _picture.On);

        fixture.Window.WindowState = WindowState.Minimized;

        Assert.False(field.IsShown);
        Assert.Contains(fixture.Window, _picture.On);
    }

    /// <summary>Ends the last drawing that runs.</summary>
    private void CompleteDraw() => _picture.Draws[^1].Drawn.SetResult();

    private void SetActive(bool isActive)
    {
        var system = Window.PlatformImpl!;
        (isActive ? system.Activated : system.Deactivated)!();
        Assert.Equal(isActive, Window.IsActive);
    }
}
