using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using QPortico.App.Command;
using QPortico.App.Hosts;
using QPortico.App.I18n;
using QPortico.App.Tests.Session;
using QPortico.App.View;
using QPortico.Ui.Hosts;

namespace QPortico.Ui.Tests.Hosts;

/// <summary>The repeats of a key that has done its work in the panel do not reach the host.</summary>
public sealed class HostsPanelHeldKeyTests : IDisposable
{
    private static readonly HostList _list = new(
        [],
        [new("1111111111111111", "Gate", "gate.example")]
    );

    private readonly WindowFixture _fixture = new(hosts: _list);

    // The window becomes active, which ends the hold of a key.
    public HostsPanelHeldKeyTests() => Dispatcher.UIThread.RunJobs();

    private MainWindow Window => _fixture.Window;

    private HostsPanel Panel => (HostsPanel)Window.Hosts;

    private TextBox Search => Panel.FindControl<TextBox>("SearchBox")!;

    private object? Focused => Window.FocusManager!.GetFocusedElement();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData("search")]
    [InlineData("list")]
    [InlineData("menu")]
    [InlineData("letter")]
    public async Task A_key_that_connected_does_not_reach_the_host(string way)
    {
        OpenSaved();
        var key = PhysicalKey.Enter;
        switch (way)
        {
            case "search":
                Window.KeyTextInput("gate");
                Down(key);
                break;
            case "list":
                Press(PhysicalKey.ArrowDown);
                Down(key);
                break;
            case "menu":
                Press(PhysicalKey.ArrowDown);
                ChooseInMenu(UiText.HostMenuConnect, byLetter: false);
                break;
            default:
                Press(PhysicalKey.ArrowDown);
                key = ChooseInMenu(UiText.HostMenuConnect, byLetter: true);
                break;
        }
        var shell = await _fixture.Ssh.NextConnection().Shell.Bounded();
        await Wait.Until(() => Focused == _fixture.Terminal);

        await ReachesNothing(shell, key);
    }

    [AvaloniaTheory]
    [InlineData("go")]
    [InlineData("escape")]
    [InlineData("hide")]
    public async Task A_key_that_went_to_an_open_session_does_not_reach_it(string way)
    {
        OpenSaved();
        Press(PhysicalKey.ArrowDown);
        Press(PhysicalKey.Enter);
        var shell = await _fixture.Ssh.NextConnection().Shell.Bounded();
        await Wait.Until(() => Focused == _fixture.Terminal);
        // The recent host comes after the login, and closes an open menu.
        await Wait.Until(() =>
            Panel.FindControl<ListBox>("List")!.Items.Cast<HostItem>().Count(IsGate) == 2
        );
        OpenSaved();
        Assert.Same(Search, Focused);
        var key = PhysicalKey.Enter;
        switch (way)
        {
            case "go":
                Press(PhysicalKey.ArrowDown);
                ChooseInMenu(UiText.HostMenuGoToSession, byLetter: false);
                break;
            case "escape":
                key = PhysicalKey.Escape;
                Down(key);
                break;
            default:
                key = PhysicalKey.B;
                HoldShortcut();
                Assert.False(Panel.IsVisible);
                break;
        }
        await Wait.Until(() => Focused == _fixture.Terminal);

        await ReachesNothing(shell, key);
    }

    [AvaloniaFact]
    public void A_held_shortcut_shows_or_hides_it_once_and_types_nothing()
    {
        HoldShortcut();
        Assert.False(Panel.IsVisible);
        Window.KeyReleaseQwerty(PhysicalKey.B, RawInputModifiers.None);

        HoldShortcut();
        Down(PhysicalKey.B);
        Window.KeyTextInput("b");

        Assert.True(Panel.IsVisible);
        Assert.Same(Search, Focused);
        Assert.Equal("", Search.Text ?? "");
    }

    /// <summary>It would choose the first item.</summary>
    [AvaloniaFact]
    public void A_held_Enter_on_the_add_button_opens_its_menu_only()
    {
        Assert.True(Panel.FindControl<Button>("AddButton")!.Focus());

        HeadlessApplication.WithPopupWindows(() => Down(PhysicalKey.Enter));
        var menu = Assert.IsType<ContextMenu>(Panel.Menus.Last);
        menu.Items.OfType<MenuItem>().First().Focus(NavigationMethod.Directional);
        var popup = TopLevel.GetTopLevel(menu)!;
        popup.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        popup.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        Assert.True(menu.IsOpen);
        Assert.Empty(Window.OwnedWindows);
        menu.Close();
    }

    /// <summary>
    /// Windows has Shift+F10 as a key for menus in the toolkit too, which closes an open menu when that key goes up.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(RawInputModifiers.Shift)]
    [InlineData(RawInputModifiers.None)]
    public void The_menu_stays_open_when_Shift_F10_goes_up(RawInputModifiers release)
    {
        var keys = Application.Current!.PlatformSettings!.HotkeyConfiguration.OpenContextMenu;
        var gesture = new KeyGesture(Key.F10, KeyModifiers.Shift);
        keys.Add(gesture);
        try
        {
            OpenSaved();
            Press(PhysicalKey.ArrowDown);
            HeadlessApplication.WithPopupWindows(() =>
                Window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift)
            );
            var menu = Assert.IsType<ContextMenu>(Panel.Menus.Last);
            Assert.True(menu.IsOpen);

            TopLevel.GetTopLevel(menu)!.KeyReleaseQwerty(PhysicalKey.F10, release);

            Assert.True(menu.IsOpen);
            menu.Close();
        }
        finally
        {
            keys.Remove(gesture);
        }
    }

    private static bool IsGate(HostItem item) => item.Name == "Gate";

    private void OpenSaved() => _fixture.Choose(CommandId.OpenSavedHost);

    /// <summary>Chooses an item in a menu that is a window of its own, as on a desktop. The key stays down.</summary>
    private PhysicalKey ChooseInMenu(UiText text, bool byLetter)
    {
        HeadlessApplication.WithPopupWindows(() =>
            Window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift)
        );
        var menu = Assert.IsType<ContextMenu>(Panel.Menus.Last);
        var popup = TopLevel.GetTopLevel(menu)!;
        Assert.NotSame(Window, popup);
        popup.KeyReleaseQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
        var label = Messages.Get(text);
        var key = byLetter ? Enum.Parse<PhysicalKey>($"{Mnemonics.Key(label)}") : PhysicalKey.Enter;
        menu.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, label))
            .Focus(NavigationMethod.Directional);
        popup.KeyPressQwerty(key, RawInputModifiers.None);
        Assert.False(menu.IsOpen);
        return key;
    }

    private void HoldShortcut()
    {
        for (var repeat = 0; repeat < 4; repeat++)
        {
            Window.KeyPressQwerty(
                PhysicalKey.B,
                RawInputModifiers.Control | RawInputModifiers.Shift
            );
        }
    }

    private async Task ReachesNothing(FakeShell shell, PhysicalKey key)
    {
        Down(key);
        // Some systems tell the text of a key apart from it.
        Window.KeyTextInput("x");
        Down(key);
        // Another key shows that nothing came before it, and ends the hold.
        Down(PhysicalKey.Tab);
        Down(PhysicalKey.Enter);

        await Wait.Until(() => shell.Input.EndsWith("<Enter>", StringComparison.Ordinal));
        Assert.Equal("<Tab><Enter>", shell.Input);
    }

    private void Press(PhysicalKey key)
    {
        Down(key);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }

    private void Down(PhysicalKey key) => Window.KeyPressQwerty(key, RawInputModifiers.None);
}
