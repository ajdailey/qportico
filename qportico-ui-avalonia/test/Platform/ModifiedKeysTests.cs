using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using QPortico.Core.Terminal;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;
using QPortico.Ui.Tests.Terminal;

namespace QPortico.Ui.Tests.Platform;

/// <summary>Space and Enter with a modifier press nothing, in any window.</summary>
public sealed class ModifiedKeysTests : IDisposable
{
    private readonly Window _window = new() { Width = 300, Height = 400 };
    private readonly StackPanel _panel = new();

    public ModifiedKeysTests()
    {
        ModifiedKeys.Register();
        _window.Content = _panel;
    }

    private Interactive Focused => (Interactive)_window.FocusManager.GetFocusedElement()!;

    public void Dispose()
    {
        HeldKey.Clock = TimeProvider.System;
        _window.Close();
    }

    public static TheoryData<string, PhysicalKey, RawInputModifiers> Presses =>
        new MatrixTheoryData<string, PhysicalKey, RawInputModifiers>(
            [
                "button",
                "default button",
                "toggle",
                "switch",
                "check box",
                "radio button",
                "link",
                "list",
                "list box",
                "tab head",
            ],
            [PhysicalKey.Space, PhysicalKey.Enter],
            [
                RawInputModifiers.Alt,
                RawInputModifiers.Control,
                RawInputModifiers.Meta,
                RawInputModifiers.Alt | RawInputModifiers.Shift,
            ]
        );

    [AvaloniaTheory]
    [MemberData(nameof(Presses))]
    public void A_control_is_not_pressed(string kind, PhysicalKey key, RawInputModifiers held)
    {
        var count = Show(kind);

        Press(key, held);
        Assert.Equal(0, count());

        // The modifier goes up first, and the key repeats.
        _window.KeyPressQwerty(key, held);
        Press(key);
        Assert.Equal(0, count());

        // The next press alone counts again. Space types in the text field before the default button.
        Press(kind == "default button" ? PhysicalKey.Enter : key);
        Assert.Equal(1, count());
    }

    /// <summary>Windows opens the menu of the window for a key that nothing has handled.</summary>
    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("default button")]
    [InlineData("toggle")]
    [InlineData("switch")]
    [InlineData("check box")]
    [InlineData("radio button")]
    [InlineData("link")]
    [InlineData("list")]
    [InlineData("list box")]
    [InlineData("tab head")]
    public void On_Windows_Alt_and_Space_stay_for_the_menu_of_the_window(string kind)
    {
        var count = Show(kind);

        // The menu takes the releases, so each press looks like a repeat.
        Assert.False(WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        Assert.False(WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        Assert.True(WindowsKey.Press(Focused, PhysicalKey.Enter, KeyModifiers.Alt).Handled);

        Assert.Equal(0, count());
    }

    /// <summary>The user lets go of Alt first, and Space repeats.</summary>
    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("toggle")]
    [InlineData("switch")]
    [InlineData("check box")]
    [InlineData("radio button")]
    [InlineData("link")]
    [InlineData("list")]
    [InlineData("list box")]
    [InlineData("tab head")]
    public void On_Windows_a_held_Space_presses_nothing_after_Alt_is_up(string kind)
    {
        var count = Show(kind);
        WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.Alt);
        WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.Alt);
        _window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.None);
        WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.None);
        _window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal(0, count());

        Press(PhysicalKey.Space);
        Assert.Equal(1, count());
    }

    /// <summary>Some systems tell the text of a key that was handled.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_Windows_a_held_Space_types_nothing_in_a_field_that_gets_the_focus(bool isSecret)
    {
        Show("button");
        Control field = isSecret ? new SecretField() : new TextBox();
        _panel.Children.Add(field);
        _window.UpdateLayout();
        WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.Alt);
        _window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        Assert.True(field.Focus());

        for (var i = 0; i < 2; i++)
        {
            WindowsKey.Press(field, PhysicalKey.Space, KeyModifiers.None);
            _window.KeyTextInput(" ");
            Assert.True(IsEmpty());
        }
        _window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        WindowsKey.Press(field, PhysicalKey.Space, KeyModifiers.None);
        _window.KeyTextInput(" ");
        Assert.False(IsEmpty());

        bool IsEmpty() =>
            field is SecretField secret
                ? secret.IsEmpty
                : string.IsNullOrEmpty(((TextBox)field).Text);
    }

    /// <summary>The user sees no space in a password.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_Windows_a_held_Space_types_nothing_in_the_field_after_Alt_is_up(bool isSecret)
    {
        Control field = isSecret ? new SecretField() : new TextBox();
        _panel.Children.Add(field);
        Show(_window);
        Assert.True(field.Focus());
        var typed = 0;
        field.AddHandler(InputElement.TextInputEvent, (_, _) => typed++, RoutingStrategies.Tunnel);
        // The menu took the release after the first.
        Assert.False(WindowsKey.Press(field, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        Assert.False(WindowsKey.Press(field, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        _window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);

        for (var i = 0; i < 2; i++)
        {
            WindowsKey.Press(field, PhysicalKey.Space, KeyModifiers.None);
            _window.KeyTextInput(" ");
        }
        _window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal(0, typed);

        WindowsKey.Press(field, PhysicalKey.Space, KeyModifiers.None);
        _window.KeyTextInput(" ");
        Assert.Equal(1, typed);
    }

    /// <summary>The menu took the release of Space, and another key closed the menu or a pause followed.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_Windows_Space_presses_again_after_the_menu(bool isPause)
    {
        var clock = new StoppedClock();
        HeldKey.Clock = clock;
        var count = Show("button");
        WindowsKey.Press(Focused, PhysicalKey.Space, KeyModifiers.Alt);

        if (isPause)
        {
            clock.Now += HeldKey.Pause;
        }
        else
        {
            Press(PhysicalKey.Escape);
        }
        Press(PhysicalKey.Space);

        Assert.Equal(1, count());
    }

    /// <summary>The default button listens at the window, which gets the keys when nothing has the focus.</summary>
    [AvaloniaFact]
    public void Without_a_focus_the_default_button_is_not_pressed()
    {
        var count = 0;
        var button = new Button { IsDefault = true, Focusable = false };
        button.Click += (_, _) => count++;
        _panel.Children.Add(button);
        Show(_window);
        object? source = null;
        _window.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) => source = e.Source,
            RoutingStrategies.Tunnel
        );

        Press(PhysicalKey.Enter, RawInputModifiers.Alt);
        Assert.Same(_window, source);
        Assert.False(WindowsKey.Press(_window, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        Assert.Equal(0, count);

        Press(PhysicalKey.Enter);
        Assert.Equal(1, count);
    }

    /// <summary>Alt with an arrow opens a list on every system.</summary>
    [AvaloniaFact]
    public void Alt_and_an_arrow_open_a_list_and_press_no_button()
    {
        var opened = Show("list");
        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.Equal(1, opened());
        _window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.False(((ComboBox)_panel.Children[0]).IsDropDownOpen);

        _panel.Children.Clear();
        var pressed = Add("button");
        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        _window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.Equal(0, pressed());
    }

    /// <summary>The open list is a window of its own.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public void An_open_list_chooses_nothing(PhysicalKey key)
    {
        Show("list");
        var list = (ComboBox)_panel.Children[0];
        HeadlessApplication.WithPopupWindows(() => list.IsDropDownOpen = true);
        _window.UpdateLayout();
        var item = list.ContainerFromIndex(1)!;
        Assert.IsType<PopupRoot>(TopLevel.GetTopLevel(item));

        var sent = WindowsKey.Press(item, key, KeyModifiers.Alt);
        Assert.Equal(key == PhysicalKey.Enter, sent.Handled);
        Assert.Equal((-1, true), (list.SelectedIndex, list.IsDropDownOpen));

        // Released in between.
        _window.KeyReleaseQwerty(key, RawInputModifiers.None);
        WindowsKey.Press(item, key, KeyModifiers.None);
        // It passes the window and the list, and counts once.
        Assert.False(HeldKey.IsRepeat);
        Assert.Equal((1, false), (list.SelectedIndex, list.IsDropDownOpen));
    }

    /// <summary>The keys of a flyout do not pass the window under it.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public void A_button_in_a_flyout_is_not_pressed(PhysicalKey key)
    {
        Show("button");
        var count = 0;
        var inside = new Button { Content = "mock" };
        inside.Click += (_, _) => count++;
        var flyout = new Flyout { Content = inside };
        HeadlessApplication.WithPopupWindows(() => flyout.ShowAt((Control)_panel.Children[0]));
        _window.UpdateLayout();
        Assert.True(inside.Focus());
        var root = Assert.IsType<PopupRoot>(TopLevel.GetTopLevel(inside));

        root.KeyPressQwerty(key, RawInputModifiers.Alt);
        root.KeyPressQwerty(key, RawInputModifiers.None);
        root.KeyReleaseQwerty(key, RawInputModifiers.None);
        Assert.Equal(0, count);
        var sent = WindowsKey.Press(inside, key, KeyModifiers.Alt);
        Assert.Equal((key == PhysicalKey.Enter, 0), (sent.Handled, count));
        root.KeyReleaseQwerty(key, RawInputModifiers.None);

        root.KeyPressQwerty(key, RawInputModifiers.None);
        root.KeyReleaseQwerty(key, RawInputModifiers.None);
        Assert.Equal(1, count);
        flyout.Hide();
    }

    [AvaloniaFact]
    public void On_Windows_a_held_Space_presses_nothing_in_a_flyout_after_Alt_is_up()
    {
        Show("button");
        var count = 0;
        var inside = new Button { Content = "mock" };
        inside.Click += (_, _) => count++;
        var flyout = new Flyout { Content = inside };
        HeadlessApplication.WithPopupWindows(() => flyout.ShowAt((Control)_panel.Children[0]));
        _window.UpdateLayout();
        Assert.True(inside.Focus());
        var root = Assert.IsType<PopupRoot>(TopLevel.GetTopLevel(inside));

        Assert.False(WindowsKey.Press(inside, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        WindowsKey.Press(inside, PhysicalKey.Space, KeyModifiers.None);
        WindowsKey.Press(inside, PhysicalKey.Space, KeyModifiers.None);
        root.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal(0, count);

        root.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        root.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.Equal(1, count);
        flyout.Hide();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_open_menu_chooses_nothing_and_keeps_the_keys(bool isFlyout)
    {
        Show("button");
        var target = (Control)_panel.Children[0];
        var count = 0;
        var item = new MenuItem { Header = "mock" };
        item.Click += (_, _) => count++;
        var flyout = new MenuFlyout();
        var menu = new ContextMenu();
        if (isFlyout)
        {
            flyout.Items.Add(item);
            HeadlessApplication.WithPopupWindows(() => flyout.ShowAt(target));
        }
        else
        {
            menu.Items.Add(item);
            target.ContextMenu = menu;
            HeadlessApplication.WithPopupWindows(() => menu.Open(target));
        }
        _window.UpdateLayout();
        Assert.IsType<PopupRoot>(TopLevel.GetTopLevel(item));
        item.Focus();

        Assert.True(WindowsKey.Press(item, PhysicalKey.Enter, KeyModifiers.Alt).Handled);
        Assert.True(WindowsKey.Press(item, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        Assert.Equal((0, true), (count, flyout.IsOpen || menu.IsOpen));

        TopLevel.GetTopLevel(item)!.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        WindowsKey.Press(item, PhysicalKey.Enter, KeyModifiers.None);
        Assert.Equal((1, false), (count, flyout.IsOpen || menu.IsOpen));
    }

    /// <summary>AltGr with Space types a character on some layouts.</summary>
    [AvaloniaTheory]
    [InlineData(KeyModifiers.Control | KeyModifiers.Alt)]
    [InlineData(KeyModifiers.Alt)]
    public void A_field_gets_the_space(KeyModifiers held)
    {
        Show(_window);
        foreach (var field in (Control[])[new TextBox(), new SecretField()])
        {
            _panel.Children.Add(field);
            _window.UpdateLayout();
            Assert.True(field.Focus());
            var reached = false;
            field.KeyDown += (_, _) => reached = true;

            Assert.False(WindowsKey.Press(field, PhysicalKey.Space, held).Handled);

            Assert.True(reached);
        }
    }

    [AvaloniaFact]
    public void A_control_that_wants_every_key_gets_it()
    {
        var count = Show("button");
        _panel.Children[0].SetValue(ModifiedKeys.TakesAllProperty, true);

        Press(PhysicalKey.Enter, RawInputModifiers.Alt);

        Assert.Equal(1, count());
    }

    [AvaloniaFact]
    public void A_terminal_gets_every_key()
    {
        using var fixture = new TerminalFixture();

        fixture.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.Control);
        fixture.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Alt);

        Assert.Equal(
            [(" ", TerminalModifiers.Control), (null, TerminalModifiers.Alt)],
            fixture.Input.Presses.Select(press => (press.Character, press.Modifiers))
        );
    }

    /// <summary>The button ended the program with an open session.</summary>
    [AvaloniaFact]
    public void The_question_before_the_end_is_not_answered()
    {
        bool? answer = null;
        var dialog = new CloseDialog("mock", close => answer = close);
        dialog.Show();
        dialog.FindControl<Button>("CloseButton")!.Focus();

        dialog.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.Alt);
        dialog.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.Alt);
        dialog.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Alt);

        Assert.Null(answer);
        dialog.Close();
        Assert.False(answer);
    }

    /// <summary>It can be the only window of the program.</summary>
    [AvaloniaTheory]
    [InlineData(PhysicalKey.Space)]
    [InlineData(PhysicalKey.Enter)]
    public void A_message_stays_open(PhysicalKey key)
    {
        var window = new MessageWindow("title", "mock reason");
        Show(window);

        window.KeyPressQwerty(key, RawInputModifiers.Alt);
        window.KeyReleaseQwerty(key, RawInputModifiers.Alt);
        Assert.True(window.IsVisible);

        window.KeyPressQwerty(key, RawInputModifiers.None);
        if (key == PhysicalKey.Space)
        {
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }
        Assert.False(window.IsVisible);
    }

    private void Press(PhysicalKey key, RawInputModifiers held = RawInputModifiers.None)
    {
        _window.KeyPressQwerty(key, held);
        _window.KeyReleaseQwerty(key, held);
    }

    private Func<int> Show(string kind)
    {
        Show(_window);
        return Add(kind);
    }

    /// <summary>Shows a window and lets it become active, which ends the hold of a key.</summary>
    private static void Show(Window window)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.IsActive);
    }

    /// <summary>Adds a control with the focus and returns what counts its presses.</summary>
    private Func<int> Add(string kind)
    {
        var count = 0;
        Control control = kind switch
        {
            "toggle" => new ToggleButton(),
            "switch" => new ToggleSwitch(),
            "check box" => new CheckBox(),
            "radio button" => new RadioButton(),
            "list box" => new ListBox { ItemsSource = new[] { "a", "b" } },
            "tab head" => new TabStrip { ItemsSource = new[] { "a", "b" } },
            "link" => new HyperlinkButton(),
            "list" => new ComboBox { ItemsSource = new[] { "a", "b" } },
            _ => new Button { IsDefault = kind == "default button" },
        };
        _panel.Children.Add(control);
        var focused = control;
        if (kind == "default button")
        {
            focused = new TextBox();
            _panel.Children.Add(focused);
        }
        _window.UpdateLayout();
        if (control is ComboBox list)
        {
            list.DropDownOpened += (_, _) => count++;
        }
        else if (control is SelectingItemsControl items)
        {
            items.SelectionChanged += (_, _) => count++;
            focused = items.ContainerFromIndex(1)!;
        }
        else
        {
            ((Button)control).Click += (_, _) => count++;
        }
        Assert.True(focused.Focus());
        return () => count;
    }
}
