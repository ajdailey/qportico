using Avalonia.Headless.XUnit;
using Avalonia.Input;
using QPortico.Core.Terminal;

namespace QPortico.Ui.Tests.Terminal;

/// <summary>Repeats, releases and typed text, from events as the systems give them.</summary>
public sealed class KeyInputTests : KeyEventCase
{
    private const KeyModifiers _ctrl = KeyModifiers.Control;
    private const KeyModifiers _shift = KeyModifiers.Shift;
    private const KeyModifiers _alt = KeyModifiers.Alt;
    private const KeyModifiers _meta = KeyModifiers.Meta;
    private const ulong _x11AltGr = 0x80;
    private const uint _altGrSymbol = 0xfe03;

    [AvaloniaFact]
    public void A_key_that_is_down_repeats_and_goes_up_once()
    {
        Type(Key.A, PhysicalKey.A, "a");
        Type(Key.A, PhysicalKey.A, "a");
        Up(Key.A, PhysicalKey.A);
        Up(Key.A, PhysicalKey.A);
        Assert.True(Down(Key.Up, PhysicalKey.ArrowUp, null));
        Assert.True(Down(Key.Up, PhysicalKey.ArrowUp, null));
        Up(Key.Up, PhysicalKey.ArrowUp);
        // A key without a place, as F13 on X11.
        Assert.True(Down(Key.F13, PhysicalKey.None, null));
        Up(Key.F13, PhysicalKey.None);

        Assert.Equal(
            [
                "press a",
                "repeat a",
                "release Character",
                "press Up",
                "repeat Up",
                "release Up",
                "press F13",
                "release F13",
            ],
            Input.Calls
        );
        var release = Input.Presses[2];
        Assert.Equal(("a", "a", "a"), (release.Character, release.Plain, release.Base));
        Assert.Null(release.Text);
    }

    /// <summary>A shortcut's key, and one whose press went to another control.</summary>
    [AvaloniaFact]
    public void A_key_that_was_not_sent_has_no_release()
    {
        Up(Key.C, PhysicalKey.C, _ctrl | _shift);
        // It typed nothing, as with a dead key.
        Assert.False(Down(Key.E, PhysicalKey.E, "e"));
        Up(Key.E, PhysicalKey.E);

        Assert.Empty(Input.Calls);
    }

    [AvaloniaFact]
    public void Text_of_a_dead_key_or_an_input_method_belongs_to_no_key()
    {
        Assert.False(Down(Key.OemPlus, PhysicalKey.Equal, null));
        Up(Key.OemPlus, PhysicalKey.Equal);
        // X11 gives the composed character an event without a key.
        Assert.False(Down(Key.None, PhysicalKey.None, "\u00e9"));
        Keys.Type("\u00e9");
        Up(Key.E, PhysicalKey.E);
        Assert.False(Down(Key.Space, PhysicalKey.Space, " "));
        Keys.Type("\u6587\u5b57");
        Up(Key.Space, PhysicalKey.Space);
        Keys.Type("a");

        Assert.Equal(["type \u00e9", "type \u6587\u5b57", "type a"], Input.Calls);
    }

    [AvaloniaFact]
    public void Text_belongs_to_the_key_right_before_it()
    {
        Assert.False(Down(Key.A, PhysicalKey.A, "a"));
        Assert.True(Down(Key.Tab, PhysicalKey.Tab, "\t"));
        Keys.Type("a");
        Assert.False(Down(Key.A, PhysicalKey.A, "a"));
        Keys.ReleaseAll();
        Keys.Type("a");

        Assert.Equal(["press Tab", "type a", "release Tab", "type a"], Input.Calls);
    }

    [AvaloniaFact]
    public void Losing_the_focus_releases_every_key()
    {
        Keys.ModifierDown(Event(Key.LeftShift, PhysicalKey.ShiftLeft, null, 0));
        Type(Key.A, PhysicalKey.A, "A", _shift);
        Down(Key.Left, PhysicalKey.ArrowLeft, null, _shift);
        Input.Taken();

        Keys.ReleaseAll();
        Keys.ReleaseAll();
        Up(Key.Left, PhysicalKey.ArrowLeft, _shift);

        Assert.Equal(["release LeftShift", "release Character", "release Left"], Input.Calls);
        Assert.All(Input.Presses.TakeLast(3), press =>
            Assert.Equal(TerminalModifiers.None, press.Modifiers)
        );
        // The next event of a key that is still down is a press again.
        Down(Key.Left, PhysicalKey.ArrowLeft, null);
        Assert.Equal("press Left", Input.Calls[^1]);
    }

    /// <summary>The event has the state before it, the program gets the one after it.</summary>
    [AvaloniaFact]
    public void A_modifier_key_counts_from_its_press_to_its_release()
    {
        Modifier(Key.LeftShift, PhysicalKey.ShiftLeft, 0);
        Modifier(Key.LeftShift, PhysicalKey.ShiftLeft, _shift);
        Modifier(Key.RightShift, PhysicalKey.ShiftRight, _shift);
        Up(Key.LeftShift, PhysicalKey.ShiftLeft, _shift);
        Up(Key.RightShift, PhysicalKey.ShiftRight, _shift);
        Modifier(Key.LeftCtrl, PhysicalKey.ControlLeft, 0);
        Modifier(Key.LeftAlt, PhysicalKey.AltLeft, _ctrl);
        Up(Key.LeftCtrl, PhysicalKey.ControlLeft, _ctrl | _alt);
        Up(Key.LeftAlt, PhysicalKey.AltLeft, _alt);
        Modifier(Key.LWin, PhysicalKey.MetaLeft, 0);
        Up(Key.LWin, PhysicalKey.MetaLeft, _meta);

        Assert.Equal(
            [
                "Press LeftShift Shift",
                "Press RightShift Shift",
                "Release LeftShift Shift",
                "Release RightShift None",
                "Press LeftControl Control",
                "Press LeftAlt Alt, Control",
                "Release LeftControl Alt",
                "Release LeftAlt None",
                "Press LeftSuper Super",
                "Release LeftSuper None",
            ],
            Input.Presses.Select(press => press.ToString())
        );
    }

    /// <summary>Format, state and the locks a program learns.</summary>
    [AvaloniaTheory]
    [InlineData(KnownPlatformKeyInfoFormats.X11, 0x12, 192)]
    [InlineData(KnownPlatformKeyInfoFormats.X11, 0x2, 64)]
    [InlineData(KnownPlatformKeyInfoFormats.X11, 0x20, 0)]
    [InlineData(KnownPlatformKeyInfoFormats.Wayland, 0x10, 128)]
    [InlineData(KnownPlatformKeyInfoFormats.Win32, 0xa0, 192)]
    [InlineData(KnownPlatformKeyInfoFormats.Win32, 0x80, 64)]
    [InlineData(KnownPlatformKeyInfoFormats.Win32, 0x12, 0)]
    [InlineData(KnownPlatformKeyInfoFormats.MacOS, 0x10000, 64)]
    [InlineData(KnownPlatformKeyInfoFormats.MacOS, 0x20, 0)]
    [InlineData("Other", 0xffff, 0)]
    public void The_locks_come_from_the_system(string format, int state, int expected)
    {
        var e = Event(Key.Up, PhysicalKey.ArrowUp, null, 0, (ulong)state, format: format);

        Keys.Down(e);

        Assert.Equal((TerminalModifiers)expected, Input.Presses[0].Modifiers);
    }

    /// <summary>AltGr+Q on a German keyboard: X11 has a state for AltGr, Windows has Ctrl+Alt.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void AltGr_only_chooses_the_character(bool x11)
    {
        var held = x11 ? KeyModifiers.None : _ctrl | _alt;
        var state = x11 ? _x11AltGr : 0;
        var format = x11 ? KnownPlatformKeyInfoFormats.X11 : KnownPlatformKeyInfoFormats.Win32;
        var symbol = x11 ? null : "@";

        Assert.False(
            Keys.Down(Event(Key.Q, PhysicalKey.Q, "@", held, state, symbol: symbol, format: format))
        );
        Keys.Type("@");
        Keys.Up(Event(Key.Q, PhysicalKey.Q, null, held, state, format: format));

        var press = Input.Presses[0];
        Assert.Equal(("@", "@", "@", "q"), (press.Text, press.Character, press.Plain, press.Base));
        Assert.All(Input.Presses, key => Assert.Equal(TerminalModifiers.None, key.Modifiers));
        Assert.Equal(["press @", "release Character"], Input.Calls);
    }

    [AvaloniaFact]
    public void AltGr_is_a_key_of_its_own_where_the_system_says_so()
    {
        var altGr = Event(Key.RightAlt, PhysicalKey.AltRight, null, 0, 0, _altGrSymbol);
        Keys.ModifierDown(altGr);
        Keys.Up(Event(Key.RightAlt, PhysicalKey.AltRight, null, 0, _x11AltGr, _altGrSymbol));
        Modifier(Key.RightAlt, PhysicalKey.AltRight, 0);

        Assert.Equal(
            ["Press AltGr None", "Release AltGr None", "Press RightAlt Alt"],
            Input.Presses.Select(press => press.ToString())
        );
    }

    [AvaloniaFact]
    public void On_macOS_Option_only_chooses_the_character_and_Cmd_keeps_its_keys()
    {
        var keys = Create(mac: true);
        keys.Down(Event(Key.F, PhysicalKey.F, "\u0192", _alt, layoutText: "f"));
        keys.Type("\u0192");
        Assert.False(keys.Down(Event(Key.Up, PhysicalKey.ArrowUp, null, _meta)));
        Assert.False(keys.Down(Event(Key.C, PhysicalKey.C, "c", _meta)));
        keys.Type("c");

        var press = Input.Presses[0];
        Assert.Equal(
            ("\u0192", "f", TerminalModifiers.None),
            (press.Text, press.Plain, press.Modifiers)
        );
        Assert.Equal(["press \u0192", "type c"], Input.Calls);
    }

    /// <summary>macOS reports no release of a key while Cmd is down.</summary>
    [AvaloniaFact]
    public void On_macOS_releasing_Cmd_releases_the_other_keys()
    {
        var keys = Create(mac: true);
        keys.ModifierDown(Event(Key.LeftShift, PhysicalKey.ShiftLeft, null, 0));
        keys.Down(Event(Key.Up, PhysicalKey.ArrowUp, null, _shift));
        keys.ModifierDown(Event(Key.LWin, PhysicalKey.MetaLeft, null, _shift));
        Input.Presses.Clear();

        keys.Up(Event(Key.LWin, PhysicalKey.MetaLeft, null, _shift | _meta));

        Assert.Equal(
            ["Release LeftSuper Shift", "Release Up Shift"],
            Input.Presses.Select(press => press.ToString())
        );
    }
}
