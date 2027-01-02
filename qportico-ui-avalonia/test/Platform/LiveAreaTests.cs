using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;

namespace QPortico.Ui.Tests.Platform;

/// <summary>A screen reader says a message that appears, in each place of the program that has one.</summary>
public sealed class LiveAreaTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void An_error_of_Connect_is_said_each_time_it_appears()
    {
        _fixture.Choose(CommandId.Connect);
        var dialog = Assert.Single(Window.OwnedWindows);
        var reader = new ScreenReader(dialog);

        WindowFixture.Click(dialog.FindControl<Button>("ConnectButton")!);

        Assert.Equal(dialog.FindControl<TextBlock>("ErrorText")!.Text, Assert.Single(reader.Said));
        dialog.Close();
    }

    [AvaloniaFact]
    public void An_error_of_Preferences_is_said()
    {
        _fixture.Choose(CommandId.Preferences);
        var dialog = Assert.Single(Window.OwnedWindows);
        var reader = new ScreenReader(dialog);

        dialog
            .FindControl<LiveArea>("ErrorArea")!
            .Show(dialog.FindControl<TextBlock>("ErrorText")!, "mock error");

        Assert.Equal(["mock error"], reader.Said);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task The_messages_and_banners_of_a_session_are_said()
    {
        await _fixture.Open();
        var session = _fixture.Session;
        session.ShowMessage(null);
        var reader = new ScreenReader(Window);

        session.ShowMessage(new SessionMessage("mock end", MessageSeverity.Error, []));
        session.ShowMessage(null);
        session.ShowMessage(new SessionMessage("mock again", MessageSeverity.Error, []));
        session.ShowBanner([new HostBanner("mock mark", "mock banner")]);

        Assert.Equal(["mock end", "mock again", "mock mark", "mock banner"], reader.Said);
    }

    [AvaloniaFact]
    public async Task A_refused_paste_of_a_password_is_said()
    {
        await _fixture.Open();
        _fixture.Session.Ask(
            new QuestionForm("mock", UiText.ButtonConnect, UiText.ButtonCancel)
            {
                Fields = [new("_Password:", true)],
            },
            _ => { }
        );
        Window.UpdateLayout();
        var reader = new ScreenReader(Window);
        var field = _fixture.Session.GetVisualDescendants().OfType<SecretField>().Single();

        await Window.Clipboard!.SetTextAsync("one\ntwo");
        await field.PasteAsync();

        Assert.Equal([Messages.Get(UiText.SecretSeveralLines)], reader.Said);
    }

    [AvaloniaFact]
    public async Task A_screen_reader_finds_a_tab_that_was_hidden()
    {
        await _fixture.Open();
        var first = _fixture.Terminal;
        var reader = new ScreenReader(Window);
        Assert.True(reader.Finds(first));
        await _fixture.Open("lake");
        reader.Read();

        Window.SelectNeighbor(-1);

        Assert.True(first.IsEffectivelyVisible);
        Assert.True(reader.Finds(first));
    }

    /// <summary>A closed area has no room, and Tab does not stop in it.</summary>
    [AvaloniaFact]
    public void A_closed_area_is_as_good_as_hidden()
    {
        var (text, button) = (new TextBlock(), new Button { Content = "mock" });
        var area = new LiveArea { Child = new StackPanel { Children = { text, button } } };
        var window = new Window { Content = new StackPanel { Children = { area } } };
        window.Show();

        Assert.Equal(0, area.Bounds.Height);
        Assert.False(button.Focus());

        area.Show(text, "mock text");
        window.UpdateLayout();
        Assert.True(area.Bounds.Height >= text.Bounds.Height + button.Bounds.Height);
        Assert.True(button.Focus());

        area.Show(text, null);
        window.UpdateLayout();
        Assert.Equal(0, area.Bounds.Height);
        Assert.False(button.IsFocused);
        window.Close();
    }
}
