using System.Globalization;
using System.Text.RegularExpressions;
using QPortico.Core.Terminal;

namespace QPortico.Terminal.Tests.Engine;

/// <summary>The keys of a program that asked to tell them apart, and how that ends.</summary>
public sealed partial class ExtendedKeysTests
{
    private const string Kitty = "\e[>1u";
    private const string XtermAll = "\e[>4;2m";

    private const TerminalModifiers Shift = TerminalModifiers.Shift;
    private const TerminalModifiers Alt = TerminalModifiers.Alt;
    private const TerminalModifiers Control = TerminalModifiers.Control;

    private static readonly TerminalKeyPress _shiftEnter = new(TerminalKey.Enter, Shift);
    private static readonly TerminalKeyPress _interrupt = new(
        TerminalKey.Character,
        Control,
        "c",
        "c"
    );

    /// <summary>The reason the feature exists.</summary>
    [Theory]
    [InlineData("", "\r")]
    [InlineData("\e[>1u", "\e[13;2u")]
    [InlineData("\e[>4;1m", "\e[27;2;13~")]
    [InlineData("\e[>4;2m", "\e[27;2;13~")]
    public void Shift_Enter_differs_only_for_a_program_that_asks(string output, string sent)
    {
        Assert.Equal(sent, Sent(output, _shiftEnter));
        Assert.Equal("\r", Sent(output, new TerminalKeyPress(TerminalKey.Enter)));
    }

    /// <summary>
    /// xterm leaves Alt out of the modifiers on level 1, although its documentation counts it, and has a
    /// control code for two more signs.
    /// </summary>
    [Theory]
    [InlineData("kitty", "\e[>1u")]
    [InlineData("kitty", "\e[?1h\e=\e[>1u")]
    [InlineData("xterm1", "\e[>4;1m")]
    [InlineData("xterm2", "\e[>4;2m")]
    public void Keys_are_sent_as_recorded(string form, string output)
    {
        using var terminal = Create(output);
        var compared = 0;
        var different = new List<string>();
        foreach (var fields in Recorded().Where(fields => fields[0] == form))
        {
            var modifiers = (TerminalModifiers)int.Parse(fields[2], CultureInfo.InvariantCulture);
            var (typed, plain) = fields.Length > 4 ? (fields[4], fields[5]) : (null, null);
            if (
                form == "xterm1"
                && (
                    modifiers.HasFlag(Alt) && modifiers != Alt
                    || modifiers.HasFlag(Control) && typed is "{" or "|"
                )
            )
            {
                continue;
            }
            terminal.Emulator.Press(
                new TerminalKeyPress(Enum.Parse<TerminalKey>(fields[1]), modifiers, typed, plain)
            );
            var sent = terminal.TakeInput();
            compared++;
            if (sent != Escapes().Replace(fields[3], Character))
            {
                different.Add($"{string.Join(' ', fields)}: {sent.Replace("\e", "ESC")}");
            }
        }

        Assert.Empty(different);
        Assert.InRange(compared, 100, 250);

        static string Character(Match escape) =>
            char.ConvertFromUtf32(
                int.Parse(
                    escape.Groups[1].ValueSpan,
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture
                )
            );
    }

    /// <summary>What the recording has no key for, or where the documentation counts.</summary>
    [Theory]
    [InlineData("\e[>1u", TerminalKey.F2, 0, "\e[Q")]
    [InlineData("\e[>1u", TerminalKey.F4, 5, "\e[1;6S")]
    [InlineData("\e[>1u", TerminalKey.Left, 4, "\e[1;5D")]
    [InlineData("\e[>1u", TerminalKey.PageUp, 1, "\e[5;2~")]
    [InlineData("\e[>1u", TerminalKey.KeypadSubtract, 0, "-")]
    [InlineData("\e[>1u", TerminalKey.KeypadSubtract, 4, "\e[57412;5u")]
    [InlineData("\e[>1u", TerminalKey.KeypadMultiply, 4, "\e[57411;5u")]
    [InlineData("\e[>1u", TerminalKey.KeypadDivide, 2, "\e[57410;3u")]
    [InlineData("\e[>4;1m", TerminalKey.Enter, 6, "\e[27;7;13~")]
    [InlineData("\e[>4;1m", TerminalKey.Tab, 6, "\e[27;7;9~")]
    [InlineData("\e[20h\e[>1u", TerminalKey.Enter, 0, "\r\n")]
    [InlineData("\e[20h\e[>1u", TerminalKey.Enter, 1, "\e[13;2u")]
    public void Other_keys_have_the_documented_form(
        string output,
        TerminalKey key,
        int modifiers,
        string sent
    ) => Assert.Equal(sent, Sent(output, new TerminalKeyPress(key, (TerminalModifiers)modifiers)));

    [Theory]
    [InlineData("+", null, 5, "\e[43;6u")]
    [InlineData("+", "=", 5, "\e[61;6u")]
    [InlineData("\u0441", "\u0441", 2, "\e[1089;3u")]
    [InlineData("\U0001F600", null, 2, "\e[128512;3u")]
    [InlineData("ab", null, 2, "\eab")]
    [InlineData("", null, 2, "")]
    public void A_character_is_named_by_its_number(
        string typed,
        string? plain,
        int modifiers,
        string sent
    ) =>
        Assert.Equal(
            sent,
            Sent(
                Kitty,
                new TerminalKeyPress(
                    TerminalKey.Character,
                    (TerminalModifiers)modifiers,
                    typed,
                    plain
                )
            )
        );

    /// <summary>
    /// A program can end without turning its form off. The user can then still type a command, and
    /// <c>reset</c> sends <c>ESC c</c>.
    /// </summary>
    [Theory]
    [InlineData(Kitty)]
    [InlineData(XtermAll)]
    [InlineData("\e[=31;1u\e[>7u")]
    public void The_keys_of_a_command_line_stay_as_they_are(string output)
    {
        using var terminal = Create(output);

        terminal.Emulator.Type("Reset!");
        terminal.Emulator.Press(new TerminalKeyPress(TerminalKey.Backspace));
        terminal.Emulator.Press(new TerminalKeyPress(TerminalKey.Tab));
        terminal.Emulator.Press(new TerminalKeyPress(TerminalKey.Enter));
        Assert.Equal("Reset!\u007F\t\r", terminal.TakeInput());

        terminal.Write("\ec").Emulator.Press(_interrupt);
        Assert.Equal("\u0003", terminal.TakeInput());
    }

    /// <summary>
    /// With all keys as codes no command can be typed, so only the reset of the user ends it. It works on either
    /// screen.
    /// </summary>
    [Theory]
    [InlineData("\e[>31u")]
    [InlineData("\e[?1049h\e[=8u")]
    public void The_reset_of_the_user_ends_all_keys_as_codes(string output)
    {
        using var terminal = Create(output);
        terminal.Emulator.Press(new TerminalKeyPress(TerminalKey.Enter));
        Assert.Equal("\e[13u", terminal.TakeInput());

        terminal.Emulator.Reset(keepsText: true);

        terminal.Emulator.Type("reset");
        terminal.Emulator.Press(new TerminalKeyPress(TerminalKey.Enter));
        terminal.Emulator.Press(_interrupt);
        Assert.Equal("reset\r\u0003", terminal.TakeInput());
    }

    [Theory]
    [InlineData("\e[>1u\e[<u")]
    [InlineData("\e[>1u\e[<9u")]
    [InlineData("\e[>1u\e[<65535u")]
    [InlineData("\e[>1u\e[>u")]
    [InlineData("\e[=1u\e[=u")]
    [InlineData("\e[=1u\e[=1;3u")]
    [InlineData("\e[=64;1u")]
    [InlineData("\e[=1;4u")]
    [InlineData("\e[>4;2m\e[>4m")]
    [InlineData("\e[>4;2m\e[>4;m")]
    [InlineData("\e[>4;2m\e[>4;0m")]
    [InlineData("\e[>4;2m\e[>m")]
    [InlineData("\e[>4;2m\e[>4n")]
    [InlineData("\e[>4;3m")]
    [InlineData("\e[>4:1;2m")]
    [InlineData("\e[>1;2m")]
    [InlineData("\e[>1u\e[>4;2m\ec")]
    [InlineData("\e[>1u\e[>4;2m\e[!p")]
    // Both screens, whichever shows.
    [InlineData("\e[>1u\e[?1049h\e[>1u\e[!p\e[?1049l")]
    [InlineData("\e[?1049h\e[>1u\e[>4;2m\e[?1049l\e[!p\e[?1049h")]
    public void A_program_or_a_reset_turns_it_off(string output) =>
        Assert.Equal("\u0003", Sent(output, _interrupt));

    /// <summary>Each screen has flags of its own, and those of the alternate one end with it.</summary>
    [Theory]
    [InlineData("\e[>1u\e[?1049h", 0)]
    [InlineData("\e[>1u\e[?1049h\e[?1049l", 1)]
    [InlineData("\e[?1049h\e[>1u", 1)]
    [InlineData("\e[?1049h\e[>1u\e[?1049l", 0)]
    [InlineData("\e[?1049h\e[>1u\e[?1049l\e[?1049h", 0)]
    [InlineData("\e[?1049h\e[>1u\e[?1049h", 1)]
    [InlineData("\e[?1047h\e[>1u\e[?47l\e[?47h", 0)]
    [InlineData("\e[>1u\e[>0u\e[<u", 1)]
    [InlineData("\e[=2;2u\e[=1;2u\e[=2;3u", 1)]
    [InlineData("\e[>31u", 31)]
    [InlineData("\e[>63u", 31)]
    [InlineData("\e[=18;1u\e[=5;2u\e[=2;3u", 21)]
    public void A_program_can_ask_for_the_flags(string output, int flags)
    {
        using var terminal = Create(output);

        terminal.Write("\e[?u");

        Assert.Equal($"\e[?{flags}u", terminal.TakeReplies());
    }

    /// <summary>
    /// The next full-screen program ends what one that crashed left on, but a program can also turn it on
    /// before it enters the screen.
    /// </summary>
    [Theory]
    [InlineData("\e[?1049h\e[>4;2m", true)]
    [InlineData("\e[?1049h\e[>4;2m\e[?1049h\e[?1049l", false)]
    [InlineData("\e[>4;2m\e[?1049h\e[?1049l", true)]
    [InlineData("\e[>4;2m\e[?1049h\e[>4m\e[?1049l", false)]
    public void Leaving_the_alternate_screen_ends_what_was_turned_on_there(
        string output,
        bool on
    ) => Assert.Equal(on ? "\e[27;5;99~" : "\u0003", Sent(output, _interrupt));

    /// <summary>A host cannot fill the memory, and the oldest go first.</summary>
    [Fact]
    public void Only_some_flags_are_saved()
    {
        using var terminal = Create(Kitty + string.Concat(Enumerable.Repeat("\e[>0u", 100_000)));
        const int Saved = Terminal.Engine.ExtendedKeys.MostSaved;

        Assert.Equal("\e[?0u", terminal.Write($"\e[<{Saved}u\e[?u").TakeReplies());
        terminal.Write(Kitty + string.Concat(Enumerable.Repeat("\e[>0u", Saved)));
        Assert.Equal("\e[?1u", terminal.Write($"\e[<{Saved}u\e[?u").TakeReplies());
        Assert.Equal("\e[?0u", terminal.Write("\e[<u\e[?u").TakeReplies());
    }

    [Fact]
    public void Pasted_and_typed_text_does_not_change()
    {
        using var terminal = Create(Kitty + XtermAll);

        terminal.Emulator.Type("A\u0441");
        terminal.Emulator.Paste("b\nc");

        Assert.Equal("A\u0441b\rc", terminal.TakeInput());
    }

    private static string Sent(string output, TerminalKeyPress press)
    {
        using var terminal = Create(output);
        terminal.Emulator.Press(press);
        Assert.Equal("", terminal.TakeReplies());
        return terminal.TakeInput();
    }

    private static TestTerminal Create(string output) => new TestTerminal().Write(output);

    private static IEnumerable<string[]> Recorded()
    {
        using var file = new StreamReader(
            typeof(ExtendedKeysTests).Assembly.GetManifestResourceStream("extended-keys.txt")!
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
