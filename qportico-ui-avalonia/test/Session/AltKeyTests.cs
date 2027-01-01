using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.App.Tests.Session;
using QPortico.Core.Ssh;
using QPortico.Ui.Platform;
using MouseButton = Avalonia.Input.MouseButton;

namespace QPortico.Ui.Tests.Session;

/// <summary>Who gets Alt and F10: the program in the terminal, or the menus.</summary>
public sealed class AltKeyTests : IDisposable
{
    private readonly WindowFixture _fixture = new();

    private MainWindow Window => _fixture.Window;

    private Menu Menu => Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public async Task Alt_with_a_letter_goes_to_the_program_and_opens_no_menu()
    {
        var (shell, _) = await _fixture.Open();

        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.F, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        await Wait.Until(() => shell.Input == "<Character>");
        Assert.False(Menu.IsOpen);
        Assert.True(_fixture.Terminal.IsFocused);
    }

    [AvaloniaFact]
    public async Task A_tap_of_Alt_opens_the_menu_bar_and_Escape_returns()
    {
        var (_, emulator) = await _fixture.Open();
        var calls = emulator.Calls.Count;

        Tap();

        Assert.True(Menu.IsOpen);
        Assert.True(Window.GetValue(AccessText.ShowAccessKeyProperty));
        Assert.False(_fixture.Terminal.IsFocused);
        Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.None);
        Assert.True(Menu.Items.OfType<MenuItem>().ElementAt(2).IsSubMenuOpen);
        Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Assert.False(Menu.IsOpen);
        Assert.False(Window.GetValue(AccessText.ShowAccessKeyProperty));

        Tap();
        Assert.True(Menu.IsOpen);
        Tap();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Assert.False(Menu.IsOpen);

        Window.KeyTextInput("end");
        await Wait.Until(() => emulator.Calls.Contains("type end"));
        Assert.DoesNotContain(emulator.Calls.Skip(calls), call =>
            call.StartsWith("press", StringComparison.Ordinal)
        );
    }

    [AvaloniaTheory]
    [InlineData("right")]
    [InlineData("click")]
    [InlineData("wheel")]
    [InlineData("key")]
    [InlineData("shift")]
    [InlineData("focus")]
    public async Task Alt_with_anything_else_is_no_tap(string what)
    {
        await _fixture.Open();
        var place = new Avalonia.Point(300, 300);
        var alt = what == "right" ? PhysicalKey.AltRight : PhysicalKey.AltLeft;

        Window.KeyPressQwerty(alt, RawInputModifiers.None);
        switch (what)
        {
            case "click":
                Window.MouseDown(place, MouseButton.Left, RawInputModifiers.Alt);
                Window.MouseUp(place, MouseButton.Left, RawInputModifiers.Alt);
                break;
            case "wheel":
                Window.MouseWheel(place, new(0, 1), RawInputModifiers.Alt);
                break;
            case "key":
                Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.Alt);
                break;
            case "shift":
                Window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Alt);
                break;
            case "focus":
                Window.FocusManager!.Focus(null);
                _fixture.Terminal.Focus();
                break;
        }
        // The key repeats while it is held.
        Window.KeyPressQwerty(alt, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(alt, RawInputModifiers.None);

        Assert.False(Menu.IsOpen);
        Assert.True(_fixture.Terminal.IsFocused);
        Tap();
        Assert.True(Menu.IsOpen);
    }

    [AvaloniaFact]
    public async Task Alt_that_answered_a_question_is_no_tap_and_hides_the_letters()
    {
        SshTrust? trusted = null;
        _fixture.Ssh.Login = async (questions, cancel) =>
            trusted = await questions.TrustHostAsync(FakeSsh.HostKey, hasAuthority: false, cancel);
        _fixture.Controller.Open(new("river", null));
        await Wait.Until(() => _fixture.Session.Question?.IsKeyboardFocusWithin == true);

        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Assert.True(Window.GetValue(AccessText.ShowAccessKeyProperty));
        Window.KeyPressQwerty(PhysicalKey.T, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.T, RawInputModifiers.Alt);
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        Assert.False(Menu.IsOpen);
        Assert.False(Window.GetValue(AccessText.ShowAccessKeyProperty));
        await Wait.Until(() => trusted == SshTrust.Always);
        Tap();
        Assert.True(Menu.IsOpen);
    }

    [AvaloniaFact]
    public void Without_a_terminal_Alt_with_a_letter_opens_a_menu()
    {
        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Alt);

        Assert.True(Menu.Items.OfType<MenuItem>().First().IsSubMenuOpen);
        Menu.Close();
    }

    [AvaloniaFact]
    public async Task F10_goes_to_the_program_and_the_context_menu_has_the_edit_commands()
    {
        var (shell, _) = await _fixture.Open();

        Window.KeyPressQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
        Window.KeyReleaseQwerty(PhysicalKey.F10, RawInputModifiers.Shift);
        await Wait.Until(() => shell.Input == "<F10>");

        var menu = _fixture.Session.FindControl<Decorator>("TerminalHost")!.ContextMenu!;
        Assert.False(menu.IsOpen);
        AccessKeys.Check(menu.Items.OfType<MenuItem>());
        Assert.Equal(
            [
                CommandId.Copy,
                CommandId.Paste,
                CommandId.SelectAll,
                CommandId.CopyPicture,
                CommandId.SavePicture,
                CommandId.ResetTerminal,
            ],
            menu.Items.OfType<CommandMenuItem>().Select(item => item.Id)
        );
        Window.MouseDown(new(300, 300), MouseButton.Right);
        Window.MouseUp(new(300, 300), MouseButton.Right);
        Assert.True(menu.IsOpen);
        menu.Close();
    }

    private void Tap()
    {
        Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
    }
}
