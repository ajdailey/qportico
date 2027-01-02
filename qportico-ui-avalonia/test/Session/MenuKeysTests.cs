using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.App.Command;
using QPortico.App.Tests.Session;
using QPortico.Ui.Platform;
using QPortico.Ui.Tests.Platform;
using MouseButton = Avalonia.Input.MouseButton;

namespace QPortico.Ui.Tests.Session;

/// <summary>Where a key goes while a menu is open, however it was opened.</summary>
public sealed class MenuKeysTests : IDisposable
{
    private const int _edit = 1;
    private const int _view = 2;
    private const int _help = 4;

    private readonly WindowFixture _fixture = new();
    private readonly List<CommandId> _chosen = [];

    public MenuKeysTests() => Window.CommandChosen += _chosen.Add;

    private MainWindow Window => _fixture.Window;

    private Menu Menu => Assert.IsType<Menu>(Window.FindControl<Decorator>("MenuHost")!.Child);

    public void Dispose() => _fixture.Dispose();

    /// <summary>Warnings, a button of the window, has the same letter.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_letter_chooses_the_item_and_not_a_button_of_the_window(bool session)
    {
        if (session)
        {
            await _fixture.Open();
        }
        Window.ShowWarningMarker(true);
        Click(Top(_edit));
        Item(CommandId.ResetTerminal).IsEnabled = true;

        Press(PhysicalKey.R);

        Assert.Equal([CommandId.ResetTerminal], _chosen);
        Assert.False(Menu.IsOpen);
    }

    /// <summary>The Edit menu has no W, a disabled item counts as none, and the button is Warnings.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.R)]
    [InlineData(PhysicalKey.W)]
    [InlineData(PhysicalKey.Digit1)]
    [InlineData(PhysicalKey.Space)]
    [InlineData(PhysicalKey.Tab)]
    [InlineData(PhysicalKey.F10)]
    [InlineData(PhysicalKey.Delete)]
    public async Task A_key_without_an_item_does_nothing(PhysicalKey key)
    {
        var (shell, emulator) = await _fixture.Open();
        Window.ShowWarningMarker(true);
        Click(Top(_edit));
        Item(CommandId.ResetTerminal).IsEnabled = false;

        Press(key);
        Window.KeyTextInput("x");

        Assert.Empty(_chosen);
        Assert.True(Top(_edit).IsSubMenuOpen);
        Assert.False(_fixture.Terminal.IsFocused);
        await Marker(shell, emulator);
    }

    [AvaloniaFact]
    public async Task A_shortcut_does_not_run_behind_a_menu()
    {
        await _fixture.Open();
        Click(Top(_help));

        Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Empty(_chosen);
        Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.Equal([CommandId.Paste], _chosen);
    }

    /// <summary>Only the first press counts, until the key goes up.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.A)]
    [InlineData(PhysicalKey.Enter)]
    public async Task A_key_that_is_held_after_its_choice_does_not_type(PhysicalKey key)
    {
        var (shell, emulator) = await _fixture.Open();
        Click(Top(_edit));
        Item(CommandId.SelectAll).Focus();

        Window.KeyPressQwerty(key, RawInputModifiers.None);
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Window.KeyPressQwerty(key, RawInputModifiers.None);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);

        Assert.Equal([CommandId.SelectAll], _chosen);
        await Marker(shell, emulator);
        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Wait.Until(() => shell.Input.EndsWith("<Enter>", StringComparison.Ordinal));
    }

    /// <summary>The key went up in another program, which this one does not see.</summary>
    [AvaloniaFact]
    public async Task A_held_key_counts_as_released_after_a_change_of_the_window()
    {
        var (shell, _) = await _fixture.Open();
        Click(Top(_edit));
        Item(CommandId.SelectAll).Focus();
        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        // What the system tells the window.
        Window.PlatformImpl!.Deactivated!();
        Window.PlatformImpl!.Activated!();
        await Wait.Until(() => _fixture.Terminal.IsFocused);

        Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);

        await Wait.Until(() => shell.Input == "<Enter>");
    }

    [AvaloniaTheory]
    [InlineData("mouse")]
    [InlineData("Alt")]
    [InlineData("Alt and letter")]
    public async Task Letters_go_through_the_menus_down_to_an_item(string opened)
    {
        if (opened != "Alt and letter")
        {
            await _fixture.Open();
        }
        Window.ShowWarningMarker(true);
        switch (opened)
        {
            case "mouse":
                Click(Top(_view));
                break;
            case "Alt":
                Press(PhysicalKey.AltLeft);
                Press(PhysicalKey.V);
                break;
            default:
                Window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
                Window.KeyPressQwerty(PhysicalKey.V, RawInputModifiers.Alt);
                Window.KeyReleaseQwerty(PhysicalKey.V, RawInputModifiers.Alt);
                Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
                break;
        }
        Assert.True(Top(_view).IsSubMenuOpen);

        Press(PhysicalKey.C);
        var colors = Top(_view).Items.OfType<MenuItem>().ElementAt(1);
        Assert.True(colors.IsSubMenuOpen);
        // The outer menu has an O, the inner one none.
        Press(PhysicalKey.O);
        Assert.Empty(_chosen);
        Press(PhysicalKey.R);

        Assert.Equal([CommandId.ColorsGraphite], _chosen);
        Assert.True(Item(CommandId.ColorsGraphite).IsChecked);
        Assert.False(Menu.IsOpen);
    }

    /// <summary>The key of the place counts on a layout of another script.</summary>
    [AvaloniaTheory]
    [InlineData("A")]
    [InlineData("\u0444")]
    [InlineData(null)]
    public async Task Capitals_and_other_scripts_choose_too(string? symbol)
    {
        await _fixture.Open();
        Click(Top(_edit));

        Window.KeyPress(Key.None, RawInputModifiers.None, PhysicalKey.A, symbol);

        Assert.Equal([CommandId.SelectAll], _chosen);
    }

    [AvaloniaFact]
    public async Task The_context_menu_of_the_terminal_takes_letters_too()
    {
        // A key whose release went to another window, and which repeated before.
        Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        var (shell, emulator) = await _fixture.Open();
        Window.ShowWarningMarker(true);
        var menu = _fixture.Session.FindControl<Decorator>("TerminalHost")!.ContextMenu!;
        Window.MouseDown(new(300, 300), MouseButton.Right);
        Window.MouseUp(new(300, 300), MouseButton.Right);
        Assert.True(menu.IsOpen);

        Press(PhysicalKey.W);
        Press(PhysicalKey.Enter);
        Assert.True(menu.IsOpen);
        Assert.Empty(_chosen);
        Press(PhysicalKey.R);

        Assert.False(menu.IsOpen);
        Assert.Equal([CommandId.ResetTerminal], _chosen);
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        await Marker(shell, emulator);
    }

    /// <summary>Alt+Space opens the window's menu on Windows, and the user lets go of Alt first.</summary>
    [AvaloniaFact]
    public async Task A_held_Space_sends_nothing_to_the_host_after_Alt_is_up()
    {
        var (shell, emulator) = await _fixture.Open();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        var sent = WindowsKey.Press(_fixture.Terminal, PhysicalKey.Space, KeyModifiers.Alt);
        Assert.False(sent.Handled);
        Window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        WindowsKey.Press(_fixture.Terminal, PhysicalKey.Space, KeyModifiers.None);
        Window.KeyTextInput(" ");
        Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);

        await Marker(shell, emulator);
    }

    [AvaloniaFact]
    public async Task With_two_items_of_a_letter_each_press_selects_the_next()
    {
        await _fixture.Open();
        Item(CommandId.Paste).Header = "_Copy too";
        Click(Top(_edit));

        Press(PhysicalKey.C);
        Assert.True(Item(CommandId.Copy).IsSelected);
        Press(PhysicalKey.C);
        Assert.True(Item(CommandId.Paste).IsSelected);
        Press(PhysicalKey.C);
        Assert.True(Item(CommandId.Copy).IsSelected);

        Assert.Empty(_chosen);
        Press(PhysicalKey.Enter);
        Assert.Equal([CommandId.Copy], _chosen);
    }

    /// <summary>A session can take the focus while a menu is open.</summary>
    [AvaloniaFact]
    public async Task The_menu_has_the_keys_when_the_terminal_has_the_focus()
    {
        var (shell, emulator) = await _fixture.Open();
        Click(Top(_edit));
        _fixture.Terminal.Focus();

        Press(PhysicalKey.W);
        Press(PhysicalKey.ArrowUp);
        Window.KeyTextInput("w");
        Assert.True(Menu.IsOpen);
        Press(PhysicalKey.Escape);
        Assert.False(Menu.IsOpen);

        await Marker(shell, emulator);
    }

    /// <summary>Enter without a selected item must not press the default button.</summary>
    [AvaloniaFact]
    public void A_menu_over_a_dialog_keeps_Enter_and_letters()
    {
        var clicks = 0;
        var button = new Button { Content = "_Go", IsDefault = true };
        button.Click += (_, _) => clicks++;
        var target = new Border
        {
            Width = 200,
            Height = 200,
            Child = button,
        };
        var menu = new ContextMenu { Items = { new MenuItem { Header = "_Paste" } } };
        target.ContextMenu = menu;
        var dialog = new Window { Content = target };
        dialog.Show(Window);
        menu.Open(target);

        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        dialog.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        dialog.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.None);
        dialog.KeyPressQwerty(PhysicalKey.G, RawInputModifiers.Alt);

        Assert.Equal(0, clicks);
        Assert.True(menu.IsOpen);
        menu.Close();
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(1, clicks);
        dialog.Close();
    }

    /// <summary>Only what is typed after the menu closed reaches the program.</summary>
    private async Task Marker(FakeShell shell, FakeEmulator emulator)
    {
        Menu.Close();
        await Wait.Until(() => _fixture.Terminal.IsFocused);
        Window.KeyTextInput("marker");
        await Wait.Until(() => emulator.Calls.Contains("type marker"));
        Assert.DoesNotContain(emulator.Calls, call =>
            call.StartsWith("press", StringComparison.Ordinal)
        );
        Assert.Single(emulator.Calls, call => call.StartsWith("type", StringComparison.Ordinal));
        Assert.DoesNotContain("<", shell.Input, StringComparison.Ordinal);
    }

    private MenuItem Top(int index) => Menu.Items.OfType<MenuItem>().ElementAt(index);

    private CommandMenuItem Item(CommandId command) => _fixture.Item(command);

    private void Click(MenuItem item)
    {
        Window.UpdateLayout();
        var place = item.TranslatePoint(new Point(5, 5), Window)!.Value;
        Window.MouseMove(place);
        Window.MouseDown(place, MouseButton.Left);
        Window.MouseUp(place, MouseButton.Left);
        Assert.True(item.IsSubMenuOpen);
    }

    private void Press(PhysicalKey key)
    {
        Window.KeyPressQwerty(key, RawInputModifiers.None);
        Window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }
}
