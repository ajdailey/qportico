using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QPortico.App.Command;
using QPortico.App.I18n;
using QPortico.App.View;
using QPortico.Core.Ssh;
using QPortico.Ui.Session;

namespace QPortico.Ui.Tests.Session;

/// <summary>A question that comes while the user types: how the focus gets into it and out again.</summary>
public sealed class UnaskedQuestionTests : IDisposable
{
    private readonly WindowFixture _fixture = new();
    private Task<bool> _asking = Task.FromResult(false);

    private MainWindow Window => _fixture.Window;

    private QuestionPanel Question => _fixture.Session.Question!;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Escape)]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task The_shortcut_moves_the_focus_in_and_a_refusal_moves_it_back(PhysicalKey key)
    {
        await AskAsync();

        PressShortcut();

        Assert.True(Button("DeclineButton").IsFocused);
        // Held, it stays there.
        PressShortcut();
        Assert.True(Button("DeclineButton").IsFocused);
        Press(key);
        Assert.False(await _asking.Bounded());
        await Wait.Until(() => _fixture.Terminal.IsFocused);
    }

    [AvaloniaFact]
    public async Task Tab_reaches_both_buttons_once_the_focus_is_in()
    {
        await AskAsync();
        PressShortcut();
        var seen = new HashSet<object?>();

        for (var i = 0; i < 6; i++)
        {
            Press(PhysicalKey.Tab);
            Assert.True(Question.IsKeyboardFocusWithin);
            seen.Add(Window.FocusManager!.GetFocusedElement());
        }

        Assert.Contains(Button("AcceptButton"), seen);
        Assert.Contains(Button("DeclineButton"), seen);
    }

    [AvaloniaFact]
    public async Task The_menu_moves_it_in_too()
    {
        await AskAsync();

        _fixture.Choose(CommandId.GoToQuestion);

        Assert.True(Button("DeclineButton").IsFocused);
    }

    /// <summary>A click on the text, or a Tab from another control, is not meant as a way in.</summary>
    [AvaloniaFact]
    public async Task Nothing_else_moves_it_in()
    {
        await AskAsync();
        Control[] parts = [Find("BodyText"), Find("QuoteText"), Find("HintText")];

        CheckClosed();
        // Nor after it was in there once.
        PressShortcut();
        _fixture.Terminal.Focus();
        CheckClosed();

        void CheckClosed()
        {
            foreach (var part in parts)
            {
                var place = part.TranslatePoint(new Point(5, 5), Window)!.Value;
                Window.MouseDown(place, MouseButton.Left);
                Window.MouseUp(place, MouseButton.Left);
                Assert.False(Question.IsKeyboardFocusWithin, part.Name);
            }
            Assert.All(Question.GetVisualDescendants().OfType<InputElement>(), each =>
                Assert.False(each.Focus(NavigationMethod.Tab) && Question.IsKeyboardFocusWithin)
            );
        }
    }

    [AvaloniaFact]
    public async Task Its_buttons_take_a_click_without_the_focus()
    {
        await AskAsync();

        Click(Button("DeclineButton"));

        Assert.False(await _asking.Bounded());
        Assert.True(_fixture.Terminal.IsFocused);
    }

    /// <summary>
    /// The longest one needs a scroll. Without it the user sees what is asked and the first host, the only one
    /// that a host behind cannot choose; the buttons come after all the others.
    /// </summary>
    [AvaloniaFact]
    public async Task A_question_with_the_most_hosts_shows_the_first_one_at_once()
    {
        var name = new SshKeyName(
            "ecdsa-sha2-nistp256",
            "SHA256:WWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWWW"
        );
        await AskAsync(
            new(name, "me@workstation", new SshLoginSigning("root", null) { ClaimedKey = name })
            {
                Behind = [.. Enumerable.Repeat(name, 8)],
                IsAfterUnanswered = true,
                Certificate = new("mock", ["root", "me"]),
            }
        );
        var scroll = Question.GetVisualDescendants().OfType<ScrollViewer>().First();
        var body = (SelectableTextBlock)Find("BodyText");

        Assert.True(
            EndOf("\n2. ") <= scroll.Viewport.Height,
            $"{EndOf("\n2. ")} {scroll.Viewport}"
        );

        scroll.ScrollToEnd();
        Window.UpdateLayout();
        var button = Button("AcceptButton").TranslatePoint(default, scroll)!.Value.Y;
        Assert.InRange(button, EndOf("\n8. "), scroll.Viewport.Height);

        // The end of the line before the text, seen from the top of the panel.
        double EndOf(string text) =>
            body.TranslatePoint(
                body.TextLayout.HitTestTextPosition(
                    body.Text!.IndexOf(text, StringComparison.Ordinal)
                ).BottomLeft,
                scroll
            )!.Value.Y;
    }

    /// <summary>The third refusal shows the button that allows questions again: a double click must not press it.</summary>
    [AvaloniaTheory]
    [InlineData(1000, 700)]
    [InlineData(400, 300)]
    [InlineData(260, 220)]
    public async Task The_button_after_a_pause_is_not_where_the_buttons_were(int width, int height)
    {
        Window.MinWidth = Window.MinHeight = 0;
        (Window.Width, Window.Height) = (width, height);
        await AskAsync();
        var scroll = Question.GetVisualDescendants().OfType<ScrollViewer>().First();
        scroll.ScrollToEnd();
        Window.UpdateLayout();
        Rect[] places = [PlaceOf(Button("AcceptButton")), PlaceOf(Button("DeclineButton"))];
        var resumed = 0;
        using var ended = new CancellationTokenSource();

        _fixture.Session.EndQuestion();
        _fixture.Ssh.Questions.WarnAgentPaused(
            new(TimeSpan.FromMinutes(5), () => resumed++, ended.Token)
        );
        var buttons = _fixture.Session.FindControl<StackPanel>("StripButtons")!;
        await Wait.Until(() => buttons.Children.Count == 1);
        Window.UpdateLayout();

        var again = Assert.IsType<Button>(buttons.Children[0]);
        var place = PlaceOf(again);
        Assert.True(place.Height > 0);
        // The question leaves the lower 56 pixels free, and the button is in them, however long the text is.
        var free = PlaceOf(_fixture.Session).Bottom - 56;
        Assert.All(places, each => Assert.True(each.Bottom <= free, $"{each} {free}"));
        Assert.True(place.Top >= free, $"{place} {free}");
        WindowFixture.Click(again);
        Assert.Equal(1, resumed);
    }

    /// <summary>
    /// The time to read counts from the first frame that shows it, so the view says when that is. A click on an
    /// inactive window or on a tab comes before that frame.
    /// </summary>
    [AvaloniaFact]
    public async Task The_question_is_seen_from_the_first_frame_in_the_active_window()
    {
        await _fixture.Open();
        var session = _fixture.Session;
        await _fixture.Open("other");
        var input = new RecordingInput();
        session.Attach(input);
        input.Calls.Clear();

        session.Ask(
            new QuestionForm("mock", UiText.ButtonAllowOnce, UiText.ButtonRefuse)
            {
                ComesUnasked = true,
            },
            _ => { }
        );
        await NextFrame();
        Assert.Equal(["see False"], Seen());
        Window.Tabs.Select(session);
        Assert.Equal(["see False"], Seen());
        await Wait.Until(() => input.Calls.Contains("see True"));
        Assert.Equal(["see True"], Seen());
        SetActive(false);
        Assert.Equal(["see False"], Seen());
        SetActive(true);
        Assert.Equal(["see False"], Seen());
        await Wait.Until(() => input.Calls.Contains("see True"));
        Seen();
        // Gone before its frame: that one is for nobody.
        SetActive(false);
        SetActive(true);
        SetActive(false);
        await NextFrame();
        Assert.DoesNotContain("see True", Seen());

        // Asked for after those of the view, so it comes behind them.
        async Task NextFrame()
        {
            var hasCome = false;
            Window.RequestAnimationFrame(_ => hasCome = true);
            await Wait.Until(() => hasCome);
        }

        List<string> Seen()
        {
            var seen = input
                .Calls.Where(call => call.StartsWith("see", StringComparison.Ordinal))
                .ToList();
            input.Calls.Clear();
            return seen;
        }
    }

    /// <summary>What the system tells the window.</summary>
    private void SetActive(bool isActive)
    {
        var window = Window.PlatformImpl!;
        (isActive ? window.Activated : window.Deactivated)!();
        Assert.Equal(isActive, Window.IsActive);
    }

    private async Task AskAsync(SshAgentUse? use = null)
    {
        await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        _asking = _fixture
            .Ssh.Questions.AllowAgentUseAsync(
                use ?? new(new("ssh-ed25519", "SHA256:abc"), "key", new SshUnknownSigning()),
                CancellationToken.None
            )
            .AsTask();
        await Wait.Until(() => _fixture.Session.Question is not null);
        Window.UpdateLayout();
    }

    private Control Find(string name) => Question.FindControl<Control>(name)!;

    private Button Button(string name) => (Button)Find(name);

    private Rect PlaceOf(Control control) =>
        new(control.TranslatePoint(default, Window)!.Value, control.Bounds.Size);

    private void Click(Control control)
    {
        var place = PlaceOf(control).Center;
        Window.MouseDown(place, MouseButton.Left);
        Window.MouseUp(place, MouseButton.Left);
    }

    private void PressShortcut() =>
        Window.KeyPressQwerty(PhysicalKey.J, RawInputModifiers.Control | RawInputModifiers.Shift);

    private void Press(PhysicalKey key)
    {
        Window.KeyPressQwerty(key, RawInputModifiers.None);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }
}
