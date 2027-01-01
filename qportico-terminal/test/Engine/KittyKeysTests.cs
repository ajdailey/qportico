using System.Globalization;
using System.Text.RegularExpressions;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The kitty keyboard protocol with each of its flags.</summary>
public sealed partial class KittyKeysTests
{
    private const TerminalModifiers Shift = TerminalModifiers.Shift;
    private const TerminalModifiers Alt = TerminalModifiers.Alt;
    private const TerminalModifiers Control = TerminalModifiers.Control;
    private const TerminalModifiers Super = TerminalModifiers.Super;
    private const TerminalKeyAction Repeat = TerminalKeyAction.Repeat;
    private const TerminalKeyAction Release = TerminalKeyAction.Release;

    /// <summary>Press and release of each key, with the modifiers held and with the locks on.</summary>
    [Fact]
    public void Keys_are_sent_as_recorded()
    {
        var compared = 0;
        var different = new List<string>();
        foreach (var fields in Recorded())
        {
            var flags = Number(fields[0]);
            var modifiers = (TerminalModifiers)Number(fields[2]);
            var (typed, plain) = (Field(fields[3]), Field(fields[4]));
            var isText =
                typed is not null
                && (modifiers & (Alt | Control | Super)) == TerminalModifiers.None;
            var key = new TerminalKeyPress(
                Enum.Parse<TerminalKey>(fields[1]),
                modifiers,
                typed,
                plain
            )
            {
                Text = isText ? typed : null,
                Base = plain,
                OnKeypad = fields[5] == "1",
            };
            var own = key.Key switch
            {
                TerminalKey.LeftShift => Shift,
                TerminalKey.LeftAlt => Alt,
                TerminalKey.LeftControl => Control,
                TerminalKey.LeftSuper => Super,
                _ => TerminalModifiers.None,
            };
            var sent = (
                Sent(flags, key with { Modifiers = modifiers | own }),
                Sent(flags, key with { Action = Release, Text = null })
            );
            compared++;
            if (sent != (Field(fields[6]) ?? "", Field(fields[7]) ?? ""))
            {
                different.Add($"{string.Join(' ', fields)}: {sent}".Replace("\e", "ESC"));
            }
        }

        Assert.True(different.Count == 0, string.Join("\n", different));
        Assert.InRange(compared, 2000, 3000);
    }

    /// <summary>A key that repeats, and one that goes up, for each flag alone.</summary>
    [Theory]
    [InlineData(1, "\e[C\e[C")]
    [InlineData(2, "\e[C\e[1;1:2C\e[1;1:3C")]
    [InlineData(4, "\e[C\e[C")]
    [InlineData(8, "\e[C\e[C")]
    [InlineData(16, "\e[C\e[C")]
    public void Only_the_flag_for_events_tells_them_apart(int flags, string sent)
    {
        var key = new TerminalKeyPress(TerminalKey.Right);

        Assert.Equal(
            sent,
            Sent(flags, key, key with { Action = Repeat }, key with { Action = Release })
        );
    }

    /// <summary>Text repeats as text until all keys have codes.</summary>
    [Theory]
    [InlineData(3, "aa\e[97;1:3u")]
    [InlineData(8, "\e[97u\e[97u")]
    [InlineData(10, "\e[97u\e[97;1:2u\e[97;1:3u")]
    [InlineData(26, "\e[97;;97u\e[97;1:2;97u\e[97;1:3u")]
    public void A_key_that_types_repeats(int flags, string sent)
    {
        var key = Typed("a", "a", "a");

        Assert.Equal(
            sent,
            Sent(
                flags,
                key,
                key with
                {
                    Action = Repeat,
                },
                key with
                {
                    Action = Release,
                    Text = null,
                }
            )
        );
    }

    /// <summary>
    /// A layout that is not of the US. Without the flag, Ctrl still names the key by its place, or a program would
    /// not know <c>Ctrl+C</c> there.
    /// </summary>
    [Theory]
    // A French keyboard: a in the place of q, and an unknown key with Shift.
    [InlineData(12, "a", "a", "q", 0, "\e[97::113u")]
    [InlineData(12, "A", "a", "q", 1, "\e[97:65:113;2u")]
    [InlineData(12, "1", null, "1", 1, "\e[49;2u")]
    [InlineData(12, "/", "7", "7", 1, "\e[55:47;2u")]
    [InlineData(8, "A", "a", "q", 1, "\e[97;2u")]
    // A Russian one.
    [InlineData(5, "c", "\u0441", "c", 4, "\e[1089::99;5u")]
    [InlineData(1, "c", "\u0441", "c", 4, "\e[99;5u")]
    [InlineData(1, "\u0441", "\u0441", "c", 2, "\e[1089;3u")]
    // A Latin letter with an accent in the place of the W is no W; in the place of a digit it takes that.
    [InlineData(1, "\u00e9", "\u00e9", "w", 4, "\e[233;5u")]
    [InlineData(1, "2", "\u00e9", "2", 4, "\e[50;5u")]
    // The comma key of a French layout, in the place of the M.
    [InlineData(1, ",", ",", "m", 4, "\e[44;5u")]
    [InlineData(5, ",", ",", "m", 4, "\e[44::109;5u")]
    [InlineData(5, "\u0441", "\u0441", "c", 2, "\e[1089::99;3u")]
    [InlineData(12, "\u0441", "\u0441", null, 0, "\e[1089u")]
    public void The_flag_for_alternates_names_the_other_characters_of_a_key(
        int flags,
        string typed,
        string? plain,
        string? place,
        int modifiers,
        string sent
    ) =>
        Assert.Equal(
            sent,
            Sent(
                flags,
                new TerminalKeyPress(
                    TerminalKey.Character,
                    (TerminalModifiers)modifiers,
                    typed,
                    plain
                )
                {
                    Base = place,
                }
            )
        );

    /// <summary>The text of an input method or a dead key has no key, and no control character may be in it.</summary>
    [Theory]
    [InlineData(0, "\u6587\U0001F600", "\u6587\U0001F600")]
    [InlineData(15, "\u6587\U0001F600", "\u6587\U0001F600")]
    [InlineData(16, "\u6587\U0001F600", "\u6587\U0001F600")]
    [InlineData(24, "\u6587\U0001F600", "\e[0;;25991:128512u")]
    [InlineData(31, "e\u0301", "\e[0;;101:769u")]
    [InlineData(31, "a\e\u009b\u007fb", "\e[0;;97:98u")]
    public void Composed_text_has_no_key(int flags, string text, string sent)
    {
        using var terminal = new TestTerminal().Write($"\e[={flags}u");

        terminal.Emulator.Type(text);

        Assert.Equal(sent, terminal.TakeInput());
    }

    [Fact]
    public void Pasted_text_is_no_key()
    {
        using var terminal = new TestTerminal().Write("\e[=31u");

        terminal.Emulator.Paste("a\nb");

        Assert.Equal("a\rb", terminal.TakeInput());
    }

    [Theory]
    [InlineData(TerminalKey.F13, "\e[57376u")]
    [InlineData(TerminalKey.F24, "\e[57387u")]
    [InlineData(TerminalKey.F6, "\e[17~")]
    [InlineData(TerminalKey.F10, "\e[21~")]
    [InlineData(TerminalKey.F11, "\e[23~")]
    [InlineData(TerminalKey.F12, "\e[24~")]
    [InlineData(TerminalKey.PlayPause, "\e[57430u")]
    [InlineData(TerminalKey.MediaStop, "\e[57432u")]
    [InlineData(TerminalKey.NextTrack, "\e[57435u")]
    [InlineData(TerminalKey.PreviousTrack, "\e[57436u")]
    [InlineData(TerminalKey.VolumeDown, "\e[57438u")]
    [InlineData(TerminalKey.VolumeUp, "\e[57439u")]
    [InlineData(TerminalKey.Mute, "\e[57440u")]
    public void Keys_without_a_usual_form_have_the_code_of_the_protocol(
        TerminalKey key,
        string sent
    )
    {
        Assert.Equal(sent, Sent(1, new TerminalKeyPress(key)));
    }

    [Theory]
    [InlineData(TerminalKey.CapsLock, "\e[57358u")]
    [InlineData(TerminalKey.ScrollLock, "\e[57359u")]
    [InlineData(TerminalKey.NumLock, "\e[57360u")]
    [InlineData(TerminalKey.RightShift, "\e[57447u")]
    [InlineData(TerminalKey.RightControl, "\e[57448u")]
    [InlineData(TerminalKey.RightAlt, "\e[57449u")]
    [InlineData(TerminalKey.RightSuper, "\e[57450u")]
    [InlineData(TerminalKey.AltGr, "\e[57453u")]
    public void A_modifier_key_has_a_code_only_with_all_keys(TerminalKey key, string sent)
    {
        Assert.Equal(sent, Sent(8, new TerminalKeyPress(key)));
        Assert.Equal("", Sent(23, new TerminalKeyPress(key)));
    }

    /// <summary>The keypad's own codes, with the character or the key it stands for.</summary>
    [Theory]
    [InlineData("0", 57399)]
    [InlineData("9", 57408)]
    [InlineData(".", 57409)]
    [InlineData("*", 57411)]
    [InlineData("-", 57412)]
    [InlineData("=", 57415)]
    [InlineData(",", 57416)]
    public void A_character_of_the_keypad_has_its_own_code(string typed, int code) =>
        Assert.Equal($"\e[{code}u", Sent(8, Typed(typed, typed, typed) with { OnKeypad = true }));

    [Theory]
    [InlineData(TerminalKey.Left, 57417)]
    [InlineData(TerminalKey.Right, 57418)]
    [InlineData(TerminalKey.Down, 57420)]
    [InlineData(TerminalKey.PageUp, 57421)]
    [InlineData(TerminalKey.PageDown, 57422)]
    [InlineData(TerminalKey.Home, 57423)]
    public void A_key_of_the_keypad_has_its_own_code(TerminalKey key, int code) =>
        Assert.Equal($"\e[{code}u", Sent(1, new TerminalKeyPress(key) { OnKeypad = true }));

    /// <summary>Without a request nothing of this reaches a program, and the locks change no usual form.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("\e[=4u")]
    [InlineData("\e[=16u")]
    [InlineData("\e[>4;1m")]
    [InlineData("\e[>4;2m")]
    public void Without_a_request_keys_stay_as_they_are(string output)
    {
        using var terminal = new TestTerminal().Write(output);
        const TerminalModifiers Locks = TerminalModifiers.CapsLock | TerminalModifiers.NumLock;
        var up = new TerminalKeyPress(TerminalKey.Up, Locks) { OnKeypad = true };

        Assert.True(terminal.Emulator.Press(up));
        Assert.True(terminal.Emulator.Press(up with { Action = Repeat }));
        Assert.False(terminal.Emulator.Press(up with { Action = Release }));
        Assert.True(
            terminal.Emulator.Press(Typed("A", "a", "a") with { Modifiers = Shift | Locks })
        );
        Assert.True(terminal.Emulator.Press(Typed("b", "b", "b") with { Modifiers = Super }));
        Assert.False(terminal.Emulator.Press(new(TerminalKey.LeftShift, Shift)));
        Assert.False(terminal.Emulator.Press(new(TerminalKey.Up, Super)));
        Assert.False(terminal.Emulator.Press(new(TerminalKey.F13)));

        Assert.Equal("\e[A\e[AAb", terminal.TakeInput());
    }

    /// <summary>Reading the scrollback while a key is held, or with a modifier for a selection.</summary>
    [Fact]
    public void Only_a_press_shows_the_live_screen()
    {
        using var terminal = new TestTerminal().Write("\e[=31u" + new string('\n', 20));
        terminal.Emulator.ScrollTo(3);

        terminal.Emulator.Press(new(TerminalKey.LeftAlt, Alt));
        terminal.Emulator.Press(new(TerminalKey.Up) { Action = Release });
        Assert.Equal(3, terminal.Frame.ScrollOffset);
        Assert.NotEqual("", terminal.TakeInput());

        terminal.Emulator.Press(new(TerminalKey.Up));
        Assert.Equal(0, terminal.Frame.ScrollOffset);
    }

    /// <summary>What a key types can be a part of a password, and a log line could take the key.</summary>
    [Fact]
    public void The_text_of_a_key_is_not_in_its_name()
    {
        var key = Typed("Q", "q", "q");

        Assert.Equal("Press Character None", key.ToString());
    }

    private static TerminalKeyPress Typed(string text, string plain, string place) =>
        new(TerminalKey.Character, TerminalModifiers.None, text, plain)
        {
            Text = text,
            Base = place,
        };

    private static string Sent(int flags, params TerminalKeyPress[] keys)
    {
        using var terminal = new TestTerminal().Write($"\e[={flags}u");
        return string.Concat(
            keys.Select(key =>
            {
                var sends = terminal.Emulator.Press(key);
                var sent = terminal.TakeInput();
                Assert.Equal(sent.Length > 0, sends);
                return sent;
            })
        );
    }

    private static int Number(string field) => int.Parse(field, CultureInfo.InvariantCulture);

    private static string? Field(string field) =>
        field == "-"
            ? null
            : Escapes()
                .Replace(field, escape =>
                    char.ConvertFromUtf32(
                        int.Parse(
                            escape.Groups[1].ValueSpan,
                            NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture
                        )
                    )
                );

    private static IEnumerable<string[]> Recorded()
    {
        using var file = new StreamReader(
            typeof(KittyKeysTests).Assembly.GetManifestResourceStream("kitty-keys.txt")!
        );
        while (file.ReadLine() is { } line)
        {
            if (line[0] != '#')
            {
                yield return line.Split('\t');
            }
        }
    }

    [GeneratedRegex(@"\\u\{([0-9a-f]+)\}", RegexOptions.NonBacktracking)]
    private static partial Regex Escapes();
}
