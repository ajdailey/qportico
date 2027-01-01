using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using QPortico.Core.Terminal;
using QPortico.Ui.Dialogs;
using QPortico.Ui.Platform;
using QPortico.Ui.Secrets;
using QPortico.Ui.Tests.Terminal;

namespace QPortico.Ui.Tests.Platform;

/// <summary>Space and Enter with a modifier press nothing, in any window.</summary>
public sealed class ModifiedKeysTests : IDisposable
{
    private readonly Window _window = new() { Width = 300, Height = 300 };
    private readonly StackPanel _panel = new();

    public ModifiedKeysTests()
    {
        ModifiedKeys.Register();
        _window.Content = _panel;
    }

    public void Dispose() => _window.Close();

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

        _window.KeyPressQwerty(key, held);
        _window.KeyReleaseQwerty(key, held);
        Assert.Equal(0, count());

        // The modifier goes up first, and the key repeats.
        _window.KeyPressQwerty(key, held);
        _window.KeyPressQwerty(key, RawInputModifiers.None);
        _window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Assert.Equal(0, count());

        // The next press alone counts again. Space types in the text field before the default button.
        var alone = kind == "default button" ? PhysicalKey.Enter : key;
        _window.KeyPressQwerty(alone, RawInputModifiers.None);
        _window.KeyReleaseQwerty(alone, RawInputModifiers.None);
        Assert.Equal(1, count());
    }

    /// <summary>Windows opens the menu of the window for a key that nothing has handled.</summary>
    [AvaloniaTheory]
    [InlineData("button")]
    [InlineData("check box")]
    [InlineData("toggle")]
    [InlineData("switch")]
    [InlineData("radio button")]
    [InlineData("list box")]
    [InlineData("link")]
    [InlineData("list")]
    [InlineData("default button")]
    public void On_Windows_Alt_and_Space_stay_for_the_menu_of_the_window(string kind)
    {
        var count = Show(kind);

        // The menu takes the releases, so each press looks like a repeat.
        Assert.False(Send(Key.Space, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        Assert.False(Send(Key.Space, PhysicalKey.Space, KeyModifiers.Alt).Handled);
        Assert.True(Send(Key.Enter, PhysicalKey.Enter, KeyModifiers.Alt).Handled);

        Assert.Equal(0, count());
    }

    /// <summary>Alt with an arrow opens a list on every system.</summary>
    [AvaloniaFact]
    public void Alt_and_an_arrow_open_a_list_and_press_no_button()
    {
        var opened = Show("list");
        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.Equal(1, opened());

        _panel.Children.Clear();
        var pressed = Add("button");
        _window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        _window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.Equal(0, pressed());
    }

    /// <summary>The open list is a window of its own on most systems.</summary>
    [AvaloniaTheory]
    [InlineData(Key.Enter, PhysicalKey.Enter)]
    [InlineData(Key.Space, PhysicalKey.Space)]
    public void An_open_list_chooses_nothing(Key key, PhysicalKey place)
    {
        Show("list");
        var list = (ComboBox)_panel.Children[0];
        list.IsDropDownOpen = true;
        _window.UpdateLayout();
        var item = list.ContainerFromIndex(1)!;

        Send(key, place, KeyModifiers.Alt, item);
        Assert.Equal((-1, true), (list.SelectedIndex, list.IsDropDownOpen));

        // Released in between.
        _window.KeyReleaseQwerty(place, RawInputModifiers.None);
        Send(key, place, KeyModifiers.None, item);
        Assert.Equal((1, false), (list.SelectedIndex, list.IsDropDownOpen));
    }

    /// <summary>AltGr with Space types a character on some layouts.</summary>
    [AvaloniaFact]
    public void A_field_gets_the_space()
    {
        _window.Show();
        foreach (var field in (Control[])[new TextBox(), new SecretField()])
        {
            _panel.Children.Add(field);
            _window.UpdateLayout();
            field.Focus();

            var sent = Send(Key.Space, PhysicalKey.Space, KeyModifiers.Control | KeyModifiers.Alt);

            Assert.False(sent.Handled);
        }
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

    private Func<int> Show(string kind)
    {
        _window.Show();
        return Add(kind);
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
            "link" => new HyperlinkButton(),
            "list" => new ComboBox { ItemsSource = new[] { "a", "b" } },
            _ => new Button { IsDefault = kind == "default button" },
        };
        if (control is ComboBox list)
        {
            list.DropDownOpened += (_, _) => count++;
        }
        else if (control is ListBox box)
        {
            box.SelectionChanged += (_, _) => count++;
        }
        else
        {
            ((Button)control).Click += (_, _) => count++;
        }
        _panel.Children.Add(control);
        var focused = control;
        if (kind == "default button")
        {
            focused = new TextBox();
            _panel.Children.Add(focused);
        }
        _window.UpdateLayout();
        if (control is ListBox items)
        {
            focused = items.ContainerFromIndex(1)!;
        }
        Assert.True(focused.Focus());
        return () => count;
    }

    /// <summary>Sends a key as Windows does, to a control or to the one with the focus.</summary>
    private KeyEventArgs Send(
        Key key,
        PhysicalKey place,
        KeyModifiers held,
        Interactive? target = null
    )
    {
        var e = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            PhysicalKey = place,
            KeyModifiers = held,
            PlatformKeyInfo = new PlatformKeyInfo(KnownPlatformKeyInfoFormats.Win32),
        };
        (target ?? (Interactive)_window.FocusManager.GetFocusedElement()!).RaiseEvent(e);
        return e;
    }
}
